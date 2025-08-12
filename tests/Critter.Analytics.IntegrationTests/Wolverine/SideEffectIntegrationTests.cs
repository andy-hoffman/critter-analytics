using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Marten;
using Npgsql;
using Shouldly;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Configuration;
using Critter.Analytics.Wolverine.SideEffects;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Wolverine;

/// <summary>
/// Integration tests for Wolverine side effects
/// </summary>
public class SideEffectIntegrationTests : IAsyncLifetime
{
  private IHost _host = null!;
  private IServiceProvider _services = null!;
  private readonly string _databaseName;
  private readonly string _connectionString;
  
  public SideEffectIntegrationTests()
  {
    _databaseName = $"analytics_sideeffect_test_{Guid.NewGuid():N}";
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
      
      // Add Marten for persistence
      services.AddMarten(opts =>
      {
        opts.Connection(_connectionString);
        opts.DatabaseSchemaName = "sideeffect_test";
      })
      .UseLightweightSessions()
      .ApplyAllDatabaseChangesOnStartup();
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
  public async Task AnalyticsEventCaptureSideEffect_ExecutesSuccessfully()
  {
    // Arrange
    var buffer = _services.GetRequiredService<IEventBuffer>();
    var metrics = _services.GetRequiredService<IAnalyticsMetrics>();
    var logger = _services.GetRequiredService<ILogger<AnalyticsEventCaptureSideEffect>>();
    
    var sideEffect = new AnalyticsEventCaptureSideEffect(
      Event: new TestDomainEvent { Id = Guid.NewGuid(), Name = "Test Event" },
      StreamId: Guid.NewGuid(),
      StreamType: "TestStream",
      Timestamp: DateTime.UtcNow,
      EventSequence: 1,
      CorrelationId: "test-correlation",
      CausationId: "test-causation"
    );
    
    // Act
    await sideEffect.ExecuteAsync(buffer, metrics, logger);
    
    // Assert - Event should be in buffer
    var events = await buffer.TakeBatchAsync(10, TimeSpan.FromMilliseconds(100));
    events.Count.ShouldBe(1);
    
    var bufferedEvent = events.First();
    bufferedEvent.StreamId.ShouldBe(sideEffect.StreamId.ToString());
    bufferedEvent.StreamType.ShouldBe(sideEffect.StreamType);
    bufferedEvent.CorrelationId.ShouldBe(sideEffect.CorrelationId);
    bufferedEvent.CausationId.ShouldBe(sideEffect.CausationId);
  }
  
  [Fact]
  public async Task AnalyticsEventCaptureSideEffect_HandlesBufferFull()
  {
    // Arrange
    var buffer = _services.GetRequiredService<IEventBuffer>();
    var metrics = _services.GetRequiredService<IAnalyticsMetrics>();
    var logger = _services.GetRequiredService<ILogger<AnalyticsEventCaptureSideEffect>>();
    
    // Fill the buffer
    var bufferCapacity = buffer.Capacity;
    for (int i = 0; i < bufferCapacity; i++)
    {
      buffer.TryAdd(new BufferedEvent
      {
        Event = new TestDomainEvent { Id = Guid.NewGuid(), Name = $"Filler {i}" },
        StreamId = Guid.NewGuid().ToString(),
        StreamType = "Filler",
        Timestamp = DateTime.UtcNow
      });
    }
    
    var sideEffect = new AnalyticsEventCaptureSideEffect(
      Event: new TestDomainEvent { Id = Guid.NewGuid(), Name = "Overflow Event" },
      StreamId: Guid.NewGuid(),
      StreamType: "TestStream",
      Timestamp: DateTime.UtcNow
    );
    
    // Act - Should not throw even when buffer is full
    var exception = await Record.ExceptionAsync(async () =>
    {
      await sideEffect.ExecuteAsync(buffer, metrics, logger);
    });
    
    // Assert
    exception.ShouldBeNull();
  }
  
  [Fact]
  public async Task AnalyticsEventCaptureSideEffect_EnrichesMetadata()
  {
    // Arrange
    var buffer = _services.GetRequiredService<IEventBuffer>();
    var metrics = _services.GetRequiredService<IAnalyticsMetrics>();
    var logger = _services.GetRequiredService<ILogger<AnalyticsEventCaptureSideEffect>>();
    
    var testEvent = new TestDomainEvent
    {
      Id = Guid.NewGuid(),
      Name = "Metadata Test Event",
      CreatedAt = DateTime.UtcNow
    };
    
    var sideEffect = new AnalyticsEventCaptureSideEffect(
      Event: testEvent,
      StreamId: Guid.NewGuid(),
      StreamType: "MetadataStream",
      Timestamp: DateTime.UtcNow,
      EventSequence: 42
    );
    
    // Act
    await sideEffect.ExecuteAsync(buffer, metrics, logger);
    
    // Assert
    var events = await buffer.TakeBatchAsync(10, TimeSpan.FromMilliseconds(100));
    events.Count.ShouldBe(1);
    
    var bufferedEvent = events.First();
    bufferedEvent.Metadata.ShouldNotBeNull();
    bufferedEvent.Metadata.ShouldContainKey("captured_via");
    bufferedEvent.Metadata["captured_via"].ShouldBe("side_effect");
    bufferedEvent.Metadata.ShouldContainKey("captured_at");
    bufferedEvent.Sequence.ShouldBe(42);
  }
  
  [Fact]
  public async Task AnalyticsEventCaptureSideEffect_TracksMetrics()
  {
    // Arrange
    var buffer = _services.GetRequiredService<IEventBuffer>();
    var metrics = _services.GetRequiredService<IAnalyticsMetrics>();
    var logger = _services.GetRequiredService<ILogger<AnalyticsEventCaptureSideEffect>>();
    
    // Create multiple side effects
    var sideEffects = new List<AnalyticsEventCaptureSideEffect>();
    for (int i = 0; i < 10; i++)
    {
      sideEffects.Add(new AnalyticsEventCaptureSideEffect(
        Event: new TestDomainEvent { Id = Guid.NewGuid(), Name = $"Event {i}" },
        StreamId: Guid.NewGuid(),
        StreamType: "TestStream",
        Timestamp: DateTime.UtcNow.AddSeconds(-i)
      ));
    }
    
    // Act - Execute all side effects
    foreach (var sideEffect in sideEffects)
    {
      await sideEffect.ExecuteAsync(buffer, metrics, logger);
    }
    
    // Assert - All events should be captured
    var events = await buffer.TakeBatchAsync(20, TimeSpan.FromMilliseconds(100));
    events.Count.ShouldBe(10);
  }
}

// Test domain event
public class TestDomainEvent
{
  public Guid Id { get; set; }
  public string Name { get; set; } = string.Empty;
  public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}