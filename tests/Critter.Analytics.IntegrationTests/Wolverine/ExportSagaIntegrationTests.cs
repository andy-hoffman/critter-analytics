using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Marten;
using Npgsql;
using Shouldly;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Configuration;
using Critter.Analytics.Wolverine.Sagas;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Wolverine;

/// <summary>
/// Integration tests for Export Saga
/// </summary>
public class ExportSagaIntegrationTests : IAsyncLifetime
{
  private IHost _host = null!;
  private IServiceProvider _services = null!;
  private readonly string _databaseName;
  private readonly string _connectionString;
  
  public ExportSagaIntegrationTests()
  {
    _databaseName = $"analytics_saga_test_{Guid.NewGuid():N}";
    _connectionString = $"Host=localhost;Port=5432;Database={_databaseName};Username=postgres;Password=postgres";
  }
  
  public async Task InitializeAsync()
  {
    // Create test database
    await CreateTestDatabase();
    // Build host
    var builder = Host.CreateDefaultBuilder();
    
    builder.ConfigureServices((context, services) =>
    {
      // Add logging
      services.AddLogging(logging =>
      {
        logging.SetMinimumLevel(LogLevel.Debug);
        logging.AddConsole();
      });
      
      // Add analytics with Wolverine patterns
      services.AddWolverineAnalytics(analytics =>
      {
        analytics
          .EnableRealTimeExport(true)
          .EnableEventStreamExport(true)
          .EnableAggregateExport(true)
          .WithStorage(storage =>
          {
            storage.Provider = Core.Configuration.StorageProvider.LocalFileSystem;
            storage.BasePath = Path.Combine(Path.GetTempPath(), "analytics_test", Guid.NewGuid().ToString());
          });
      });
      
      // Add Marten for saga storage
      services.AddMarten(opts =>
      {
        opts.Connection(_connectionString);
        opts.DatabaseSchemaName = "saga_test";
      })
      .UseLightweightSessions()
      .ApplyAllDatabaseChangesOnStartup();
      
      // Register saga and handlers
      services.AddScoped<ExportSaga>();
      services.AddScoped<ExportSagaHandlers>();
      services.AddScoped<ExportCompensation>();
    });
    
    _host = builder.Build();
    _services = _host.Services;
    
    await _host.StartAsync();
  }
  
  public async Task DisposeAsync()
  {
    if (_host != null)
    {
      await _host.StopAsync();
      _host.Dispose();
    }
    
    await DropTestDatabase();
  }
  
  private async Task CreateTestDatabase()
  {
    var masterConnection = "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=postgres";
    await using var conn = new NpgsqlConnection(masterConnection);
    await conn.OpenAsync();
    
    await using (var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_databaseName}", conn))
    {
      await dropCmd.ExecuteNonQueryAsync();
    }
    
    await using (var createCmd = new NpgsqlCommand($"CREATE DATABASE {_databaseName}", conn))
    {
      await createCmd.ExecuteNonQueryAsync();
    }
  }
  
  private async Task DropTestDatabase()
  {
    try
    {
      var masterConnection = "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=postgres";
      await using var conn = new NpgsqlConnection(masterConnection);
      await conn.OpenAsync();
      
      await using (var terminateCmd = new NpgsqlCommand(
        $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_databaseName}' AND pid <> pg_backend_pid()", 
        conn))
      {
        await terminateCmd.ExecuteNonQueryAsync();
      }
      
      await using (var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_databaseName}", conn))
      {
        await dropCmd.ExecuteNonQueryAsync();
      }
    }
    catch
    {
      // Ignore cleanup errors
    }
  }
  
  [Fact]
  public void ExportSaga_Start_CreatesCorrectInitialState()
  {
    // Arrange
    var logger = _services.GetRequiredService<ILogger<ExportSaga>>();
    
    var command = new StartExport
    {
      SagaId = Guid.NewGuid(),
      ScheduleName = "test-schedule",
      Type = ExportType.Incremental,
      From = DateTime.UtcNow.AddHours(-1),
      To = DateTime.UtcNow,
      FromSequence = 1000,
      ToSequence = 2000,
      IncludeEventStreams = true,
      IncludeAggregates = true,
      IncludeTimeSeries = false
    };
    
    // Act
    var (saga, started) = ExportSaga.Start(command, logger);
    
    // Assert
    saga.ShouldNotBeNull();
    saga.Id.ShouldBe(command.SagaId.Value);
    saga.ScheduleName.ShouldBe("test-schedule");
    saga.Type.ShouldBe(ExportType.Incremental);
    saga.State.ShouldBe(ExportState.Started);
    saga.PendingComponents.Count.ShouldBe(2); // EventStreams and Aggregates
    saga.PendingComponents.ShouldContain("EventStreams");
    saga.PendingComponents.ShouldContain("Aggregates");
    saga.PendingComponents.ShouldNotContain("TimeSeries");
    
    started.ShouldNotBeNull();
    started.SagaId.ShouldBe(saga.Id);
    started.ComponentCount.ShouldBe(2);
  }
  
  [Fact]
  public void ExportSaga_HandleComponentCompletion_UpdatesState()
  {
    // Arrange
    var logger = _services.GetRequiredService<ILogger<ExportSaga>>();
    
    var saga = new ExportSaga
    {
      Id = Guid.NewGuid(),
      ScheduleName = "test",
      State = ExportState.Running,
      StartedAt = DateTime.UtcNow,
      PendingComponents = new List<string> { "EventStreams", "Aggregates" },
      ComponentStatuses = new Dictionary<string, ComponentStatus>
      {
        ["EventStreams"] = ComponentStatus.Running,
        ["Aggregates"] = ComponentStatus.Pending
      }
    };
    
    var completion = new ComponentExportCompleted
    {
      SagaId = saga.Id,
      ComponentType = "EventStreams",
      Result = ComponentExportResult.CreateSuccess(
        "EventStreams",
        1000,
        TimeSpan.FromSeconds(5))
    };
    
    // Act
    saga.Handle(completion, logger);
    
    // Assert
    saga.PendingComponents.ShouldNotContain("EventStreams");
    saga.PendingComponents.Count.ShouldBe(1);
    saga.Results.Count.ShouldBe(1);
    saga.Results.First().RecordCount.ShouldBe(1000);
    saga.ComponentStatuses["EventStreams"].ShouldBe(ComponentStatus.Completed);
  }
  
  [Fact]
  public void ExportSaga_HandleComponentFailure_AddsToFailedList()
  {
    // Arrange
    var logger = _services.GetRequiredService<ILogger<ExportSaga>>();
    
    var saga = new ExportSaga
    {
      Id = Guid.NewGuid(),
      ScheduleName = "test",
      State = ExportState.Running,
      StartedAt = DateTime.UtcNow,
      PendingComponents = new List<string> { "EventStreams" },
      ComponentStatuses = new Dictionary<string, ComponentStatus>
      {
        ["EventStreams"] = ComponentStatus.Running
      }
    };
    
    var failure = new ComponentExportFailed
    {
      SagaId = saga.Id,
      ComponentType = "EventStreams",
      Error = "Storage failure",
      Duration = TimeSpan.FromSeconds(2),
      RetryCount = 1
    };
    
    // Act
    var retry = saga.Handle(failure, logger);
    
    // Assert
    saga.FailedComponents.ShouldContain("EventStreams");
    saga.RetryCount.ShouldBe(1);
  }
  
  [Fact]
  public void ExportSaga_GetTotalRecordCount_CalculatesCorrectly()
  {
    // Arrange
    var saga = new ExportSaga
    {
      Id = Guid.NewGuid(),
      Results = new List<ComponentExportResult>
      {
        ComponentExportResult.CreateSuccess("EventStreams", 1000, TimeSpan.FromSeconds(1)),
        ComponentExportResult.CreateSuccess("Aggregates", 500, TimeSpan.FromSeconds(2)),
        ComponentExportResult.CreateFailure("TimeSeries", TimeSpan.FromSeconds(1), "Test failure")
      }
    };
    
    // Act
    var total = saga.GetTotalRecordCount();
    
    // Assert
    total.ShouldBe(1500); // Failed component has 0 records
  }
  
  [Fact]
  public void ExportSaga_GetSuccessRate_CalculatesCorrectly()
  {
    // Arrange
    var saga = new ExportSaga
    {
      Id = Guid.NewGuid(),
      Results = new List<ComponentExportResult>
      {
        ComponentExportResult.CreateSuccess("EventStreams", 1000, TimeSpan.FromSeconds(1)),
        ComponentExportResult.CreateSuccess("Aggregates", 500, TimeSpan.FromSeconds(2)),
        ComponentExportResult.CreateFailure("TimeSeries", TimeSpan.FromSeconds(1), "Test failure"),
        ComponentExportResult.CreateSuccess("Other", 250, TimeSpan.FromSeconds(1))
      }
    };
    
    // Act
    var successRate = saga.GetSuccessRate();
    
    // Assert
    successRate.ShouldBe(75.0); // 3 out of 4 successful = 75%
  }
  
  [Fact]
  public void ExportSaga_AllComponentsComplete_DetectsCorrectly()
  {
    // Arrange
    var sagaWithPending = new ExportSaga
    {
      Id = Guid.NewGuid(),
      PendingComponents = new List<string> { "EventStreams" }
    };
    
    var sagaComplete = new ExportSaga
    {
      Id = Guid.NewGuid(),
      PendingComponents = new List<string>()
    };
    
    // Act & Assert
    sagaWithPending.AllComponentsComplete().ShouldBeFalse();
    sagaComplete.AllComponentsComplete().ShouldBeTrue();
  }
  
  [Fact]
  public void ExportSaga_GetDuration_CalculatesCorrectly()
  {
    // Arrange
    var startTime = DateTime.UtcNow.AddMinutes(-5);
    var endTime = DateTime.UtcNow;
    
    var runningSaga = new ExportSaga
    {
      Id = Guid.NewGuid(),
      StartedAt = startTime,
      CompletedAt = null
    };
    
    var completedSaga = new ExportSaga
    {
      Id = Guid.NewGuid(),
      StartedAt = startTime,
      CompletedAt = endTime
    };
    
    // Act
    var runningDuration = runningSaga.GetDuration();
    var completedDuration = completedSaga.GetDuration();
    
    // Assert
    runningDuration.TotalMinutes.ShouldBeInRange(4.9, 5.1); // Approximately 5 minutes
    completedDuration.TotalMinutes.ShouldBeInRange(4.9, 5.1);
  }
}