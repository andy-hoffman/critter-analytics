using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Shouldly;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Configuration;
using Critter.Analytics.Wolverine.SideEffects;
using WolverineHandlers = Critter.Analytics.Wolverine.Handlers;
using Critter.Analytics.Wolverine.Handlers;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Wolverine;

/// <summary>
/// Basic integration tests for Wolverine Analytics functionality
/// These tests verify core integration without complex Alba setup
/// </summary>
public class BasicWolverineIntegrationTests : IAsyncLifetime
{
  private IHost _host = null!;
  private IServiceProvider _services = null!;
  private readonly string _databaseName;
  private readonly string _connectionString;
  
  public BasicWolverineIntegrationTests()
  {
    _databaseName = $"analytics_test_{Guid.NewGuid():N}";
    _connectionString = $"Host=localhost;Port=5432;Database={_databaseName};Username=postgres;Password=postgres";
  }
  
  public async Task InitializeAsync()
  {
    // Create test database
    await CreateTestDatabase();
    // Build host with test database
    var builder = Host.CreateDefaultBuilder();
    
    builder.ConfigureServices((context, services) =>
    {
      // Add logging
      services.AddLogging(logging =>
      {
        logging.SetMinimumLevel(LogLevel.Debug);
        logging.AddConsole();
      });
      
      // Add Marten - required for exporters
      services.AddMarten(opts =>
      {
        opts.Connection(_connectionString);
        opts.DatabaseSchemaName = "analytics_test";
      })
      .UseLightweightSessions()
      .ApplyAllDatabaseChangesOnStartup();
      
      // Add analytics with Wolverine patterns
      services.AddWolverineAnalytics(analytics =>
      {
        analytics
          .EnableRealTimeExport(true)
          .EnableEventStreamExport(true)
          .EnableAggregateExport(true)
          .WithStorage(storage =>
          {
            storage.Provider = StorageProvider.LocalFileSystem;
            storage.BasePath = Path.Combine(Path.GetTempPath(), "analytics_test", Guid.NewGuid().ToString());
          })
          .WithRealTimeOptions(realtime =>
          {
            realtime.BufferSize = 1000;
            realtime.BatchSize = 100;
            realtime.FlushInterval = TimeSpan.FromMilliseconds(100);
          });
      });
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
    
    // Drop if exists (for test reruns)
    await using (var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_databaseName}", conn))
    {
      await dropCmd.ExecuteNonQueryAsync();
    }
    
    // Create fresh database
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
      
      // Terminate connections
      await using (var terminateCmd = new NpgsqlCommand(
        $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_databaseName}' AND pid <> pg_backend_pid()", 
        conn))
      {
        await terminateCmd.ExecuteNonQueryAsync();
      }
      
      // Drop database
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
  public void AddWolverineAnalytics_RegistersAllCoreServices()
  {
    // Assert - All core services should be registered
    var eventBuffer = _services.GetService<IEventBuffer>();
    eventBuffer.ShouldNotBeNull();
    eventBuffer.ShouldBeOfType<ChannelEventBuffer>();
    
    var stateTracker = _services.GetService<IExportStateTracker>();
    stateTracker.ShouldNotBeNull();
    
    var storageProvider = _services.GetService<IStorageProvider>();
    storageProvider.ShouldNotBeNull();
    
    var eventExporter = _services.GetService<IEventStreamExporter>();
    eventExporter.ShouldNotBeNull();
    
    var aggregateExporter = _services.GetService<IAggregateExporter>();
    aggregateExporter.ShouldNotBeNull();
    
    var timeSeriesExporter = _services.GetService<ITimeSeriesExporter>();
    timeSeriesExporter.ShouldNotBeNull();
  }
  
  [Fact]
  public void AddWolverineAnalytics_ConfiguresOptionsCorrectly()
  {
    // Assert - Options should be configured as specified
    var options = _services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AnalyticsOptions>>();
    
    options.Value.ShouldNotBeNull();
    options.Value.EnableRealTimeExport.ShouldBeTrue();
    options.Value.EnableEventStreamExport.ShouldBeTrue();
    options.Value.EnableAggregateExport.ShouldBeTrue();
    options.Value.Storage.ShouldNotBeNull();
    options.Value.Storage.Provider.ShouldBe(StorageProvider.LocalFileSystem);
    options.Value.RealTimeExport.BufferSize.ShouldBe(1000);
    options.Value.RealTimeExport.BatchSize.ShouldBe(100);
    options.Value.RealTimeExport.FlushInterval.ShouldBe(TimeSpan.FromMilliseconds(100));
  }
  
  [Fact(Skip = "Requires full Wolverine setup with IMessageBus")]
  public void AddWolverineAnalytics_RegistersWolverineHandlers()
  {
    // Assert - Message handlers should be registered
    var analyticsHandlers = _services.GetService<AnalyticsMessageHandlers>();
    analyticsHandlers.ShouldNotBeNull();
    
    var runFullExportHandler = _services.GetService<RunFullExportHandler>();
    runFullExportHandler.ShouldNotBeNull();
    
    var runIncrementalExportHandler = _services.GetService<RunIncrementalExportHandler>();
    runIncrementalExportHandler.ShouldNotBeNull();
  }
  
  [Fact]
  public async Task EventBuffer_CanAddAndRetrieveEvents()
  {
    // Arrange
    var eventBuffer = _services.GetRequiredService<IEventBuffer>();
    
    var testEvent = new BufferedEvent
    {
      Event = new TestEvent { Id = Guid.NewGuid(), Name = "Test" },
      StreamId = Guid.NewGuid().ToString(),
      StreamType = "TestStream",
      Timestamp = DateTime.UtcNow
    };
    
    // Act
    var added = eventBuffer.TryAdd(testEvent);
    var events = await eventBuffer.TakeBatchAsync(10, TimeSpan.FromMilliseconds(100));
    
    // Assert
    added.ShouldBeTrue();
    events.Count.ShouldBe(1);
    events.First().StreamId.ShouldBe(testEvent.StreamId);
  }
  
  [Fact]
  public void ConfigurationBuilder_FluentApiWorksCorrectly()
  {
    // Arrange & Act
    var builder = new WolverineAnalyticsExtensions.AnalyticsOptionsBuilder();
    
    var options = builder
      .EnableRealTimeExport(true)
      .EnableEventStreamExport(false)
      .EnableAggregateExport(true)
      .EnableTimeSeriesExport(false)
      .WithStorage(storage =>
      {
        storage.Provider = StorageProvider.S3;
        storage.BasePath = "/test/path";
      })
      .WithRealTimeOptions(realtime =>
      {
        realtime.BufferSize = 5000;
        realtime.BatchSize = 500;
        realtime.FlushInterval = TimeSpan.FromSeconds(5);
      })
      .IncludeAggregateTypes(typeof(TestAggregate))
      .Build();
    
    // Assert
    options.EnableRealTimeExport.ShouldBeTrue();
    options.EnableEventStreamExport.ShouldBeFalse();
    options.EnableAggregateExport.ShouldBeTrue();
    options.EnableTimeSeriesExport.ShouldBeFalse();
    options.Storage.Provider.ShouldBe(StorageProvider.S3);
    options.Storage.BasePath.ShouldBe("/test/path");
    options.RealTimeExport.BufferSize.ShouldBe(5000);
    options.RealTimeExport.BatchSize.ShouldBe(500);
    options.RealTimeExport.FlushInterval.ShouldBe(TimeSpan.FromSeconds(5));
    options.AggregateTypes.ShouldContain(typeof(TestAggregate));
  }
  
  [Fact]
  public async Task AnalyticsMessageHandlers_ProcessesBufferedEvents()
  {
    // Arrange
    var handler = _services.GetRequiredService<AnalyticsMessageHandlers>();
    var eventBuffer = _services.GetRequiredService<IEventBuffer>();
    
    // Add test events to buffer
    for (int i = 0; i < 5; i++)
    {
      eventBuffer.TryAdd(new BufferedEvent
      {
        Event = new TestEvent { Id = Guid.NewGuid(), Name = $"Event{i}" },
        StreamId = Guid.NewGuid().ToString(),
        StreamType = "TestStream",
        Timestamp = DateTime.UtcNow
      });
    }
    
    var command = new ProcessBufferedEvents
    {
      TriggerReason = "Test",
      BufferCount = 5,
      RequestedAt = DateTime.UtcNow
    };
    
    // Act
    var result = await handler.Handle(command);
    
    // Assert
    result.ShouldNotBeNull();
    result.Success.ShouldBeTrue();
    result.ProcessedCount.ShouldBeGreaterThanOrEqualTo(5);
  }
  
  [Fact]
  public async Task AnalyticsMessageHandlers_HandlesEmptyBuffer()
  {
    // Arrange
    var handler = _services.GetRequiredService<AnalyticsMessageHandlers>();
    
    var command = new ProcessBufferedEvents
    {
      TriggerReason = "Test Empty",
      BufferCount = 0,
      RequestedAt = DateTime.UtcNow
    };
    
    // Act
    var result = await handler.Handle(command);
    
    // Assert
    result.ShouldNotBeNull();
    result.Success.ShouldBeTrue();
    result.ProcessedCount.ShouldBe(0);
    result.DroppedCount.ShouldBe(0);
  }
  
  [Fact(Skip = "Requires full Wolverine setup with IMessageBus")]
  public async Task ExportHandlers_TriggerIncrementalExport()
  {
    // Arrange
    var handler = _services.GetRequiredService<AnalyticsMessageHandlers>();
    
    var command = new WolverineHandlers.TriggerIncrementalExport(
      DateTime.UtcNow,
      1000,
      2000);
    
    // Act
    var result = await handler.Handle(command);
    
    // Assert
    result.ShouldNotBeNull();
    result.Success.ShouldBeTrue();
  }
  
  // Note: TriggerFullExport test removed as handler doesn't exist yet
}

// Test domain classes are defined in other test files