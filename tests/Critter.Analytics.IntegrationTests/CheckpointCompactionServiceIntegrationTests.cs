using Shouldly;
using Marten;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Npgsql;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Tracking;

namespace Critter.Analytics.IntegrationTests;

/// <summary>
/// Integration tests for CheckpointCompactionService using existing PostgreSQL instance.
/// Uses configurable connection string to connect to docker compose PostgreSQL.
/// </summary>
[Collection("Integration")]
public class CheckpointCompactionServiceIntegrationTests : IAsyncLifetime
{
  private IDocumentStore _store = null!;
  private IOptionsMonitor<AnalyticsOptions> _mockOptions = null!;
  private ILogger<CheckpointCompactionService> _logger = null!;
  private CheckpointCompactionService _service = null!;
  private readonly string _connectionString;

  public CheckpointCompactionServiceIntegrationTests()
  {
    // Use existing docker compose PostgreSQL instance
    _connectionString = Environment.GetEnvironmentVariable("POSTGRES_TEST_CONNECTION") 
      ?? "Host=localhost;Port=5432;Database=compaction_test;Username=postgres;Password=postgres";
  }

  public async Task InitializeAsync()
  {
    // Create database if it doesn't exist
    await EnsureDatabaseExists(_connectionString);

    _store = DocumentStore.For(options =>
    {
      options.Connection(_connectionString);
      
      // Configure the ExportCheckpoint document
      ExportCheckpointProjection.ConfigureCheckpointDocuments(options);
    });

    _mockOptions = Substitute.For<IOptionsMonitor<AnalyticsOptions>>();
    _logger = Substitute.For<ILogger<CheckpointCompactionService>>();

    // Setup default options
    var analyticsOptions = new AnalyticsOptions
    {
      CheckpointCompaction = new CheckpointCompactionOptions
      {
        EnableCompaction = true,
        RetentionCount = 3,
        CompactionInterval = TimeSpan.FromHours(12)
      }
    };
    _mockOptions.CurrentValue.Returns(analyticsOptions);

    _service = new CheckpointCompactionService(_store, _mockOptions, _logger);

    // Ensure clean state
    await _store.Advanced.ResetAllData();
  }

  public Task DisposeAsync()
  {
    _service?.Dispose();
    _store?.Dispose();
    return Task.CompletedTask;
  }

  private static async Task EnsureDatabaseExists(string connectionString)
  {
    var builder = new NpgsqlConnectionStringBuilder(connectionString);
    var databaseName = builder.Database;
    
    // Create connection to postgres database (which should always exist)
    builder.Database = "postgres";
    var adminConnectionString = builder.ToString();

    using var connection = new NpgsqlConnection(adminConnectionString);
    await connection.OpenAsync();

    // Check if database exists
    using var checkCommand = new NpgsqlCommand(
      "SELECT 1 FROM pg_database WHERE datname = @databaseName", 
      connection);
    checkCommand.Parameters.AddWithValue("databaseName", databaseName ?? string.Empty);

    var exists = await checkCommand.ExecuteScalarAsync();
    if (exists == null)
    {
      // Create the database
      using var createCommand = new NpgsqlCommand(
        $"CREATE DATABASE \"{databaseName}\"", 
        connection);
      await createCommand.ExecuteNonQueryAsync();
    }
  }

  [Fact]
  public void Constructor_WithNullDocumentStore_ThrowsArgumentNullException()
  {
    // Act & Assert
    Should.Throw<ArgumentNullException>(() => new CheckpointCompactionService(null!, _mockOptions, _logger)).ParamName.ShouldBe("documentStore");
  }

  [Fact]
  public void Constructor_WithNullOptions_ThrowsArgumentNullException()
  {
    // Act & Assert
    Should.Throw<ArgumentNullException>(() => new CheckpointCompactionService(_store, null!, _logger)).ParamName.ShouldBe("options");
  }

  [Fact]
  public void Constructor_WithNullLogger_ThrowsArgumentNullException()
  {
    // Act & Assert
    Should.Throw<ArgumentNullException>(() => new CheckpointCompactionService(_store, _mockOptions, null!)).ParamName.ShouldBe("logger");
  }

  [Fact]
  public async Task ForceCompaction_WithNoCheckpoints_CompletesSuccessfully()
  {
    // Act & Assert - Should not throw
    await _service.ForceCompaction();
  }

  [Fact]
  public async Task ForceCompaction_WithCheckpointsOverRetentionLimit_DeletesOldestCheckpoints()
  {
    // Arrange
    var scheduleName = "test-schedule";
    var baseTime = DateTimeOffset.UtcNow.AddDays(-2); // Make them old enough

    var checkpoints = new List<ExportCheckpoint>
    {
      new() { ScheduleName = scheduleName, Timestamp = baseTime.AddHours(-4), EventSequence = 100, RecordCounts = new Dictionary<string, long> { { "Events", 10 } } },
      new() { ScheduleName = scheduleName, Timestamp = baseTime.AddHours(-3), EventSequence = 200, RecordCounts = new Dictionary<string, long> { { "Events", 20 } } },
      new() { ScheduleName = scheduleName, Timestamp = baseTime.AddHours(-2), EventSequence = 300, RecordCounts = new Dictionary<string, long> { { "Events", 30 } } },
      new() { ScheduleName = scheduleName, Timestamp = baseTime.AddHours(-1), EventSequence = 400, RecordCounts = new Dictionary<string, long> { { "Events", 40 } } },
      new() { ScheduleName = scheduleName, Timestamp = baseTime, EventSequence = 500, RecordCounts = new Dictionary<string, long> { { "Events", 50 } } }
    };

    using var session = _store.LightweightSession();
    session.Store(checkpoints.ToArray());
    await session.SaveChangesAsync();

    // Act
    await _service.ForceCompaction();

    // Assert - Should keep only the 3 most recent
    using var verifySession = _store.LightweightSession();
    var remaining = await verifySession.Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == scheduleName)
      .OrderByDescending(c => c.Timestamp)
      .ToListAsync();

    remaining.Count.ShouldBe(3);
    remaining.Select(c => c.EventSequence).ShouldBe(new[] { 500L, 400L, 300L });
  }

  [Fact]
  public async Task ForceCompaction_RespectsMinimumAge_KeepsRecentCheckpoints()
  {
    // Arrange
    var scheduleName = "test-schedule";
    var now = DateTimeOffset.UtcNow;

    var checkpoints = new List<ExportCheckpoint>
    {
      new() { ScheduleName = scheduleName, Timestamp = now, EventSequence = 500, RecordCounts = new Dictionary<string, long> { { "Events", 50 } } }, // Recent - keep
      new() { ScheduleName = scheduleName, Timestamp = now.AddHours(-1), EventSequence = 400, RecordCounts = new Dictionary<string, long> { { "Events", 40 } } }, // Recent - keep
      new() { ScheduleName = scheduleName, Timestamp = now.AddHours(-2), EventSequence = 300, RecordCounts = new Dictionary<string, long> { { "Events", 30 } } }, // Recent - should keep due to age
      new() { ScheduleName = scheduleName, Timestamp = now.AddDays(-2), EventSequence = 200, RecordCounts = new Dictionary<string, long> { { "Events", 20 } } }, // Old - can delete
      new() { ScheduleName = scheduleName, Timestamp = now.AddDays(-3), EventSequence = 100, RecordCounts = new Dictionary<string, long> { { "Events", 10 } } }  // Old - can delete
    };

    using var session = _store.LightweightSession();
    session.Store(checkpoints.ToArray());
    await session.SaveChangesAsync();

    // Act
    await _service.ForceCompaction();

    // Assert - Should keep the recent ones (within 24 hours) and up to 3 total
    using var verifySession = _store.LightweightSession();
    var remaining = await verifySession.Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == scheduleName)
      .OrderByDescending(c => c.Timestamp)
      .ToListAsync();

    remaining.Count.ShouldBe(3);
    // The 3 most recent should be kept, which includes all within 24 hours
    remaining.Select(c => c.EventSequence).ShouldBe(new[] { 500L, 400L, 300L });
  }

  [Fact]
  public async Task ForceCompaction_HandlesMultipleSchedules()
  {
    // Arrange
    var schedule1 = "schedule1";
    var schedule2 = "schedule2";
    var baseTime = DateTimeOffset.UtcNow.AddDays(-2);

    var checkpoints1 = new List<ExportCheckpoint>
    {
      new() { ScheduleName = schedule1, Timestamp = baseTime, EventSequence = 300, RecordCounts = new Dictionary<string, long> { { "Events", 30 } } },
      new() { ScheduleName = schedule1, Timestamp = baseTime.AddHours(-1), EventSequence = 200, RecordCounts = new Dictionary<string, long> { { "Events", 20 } } },
      new() { ScheduleName = schedule1, Timestamp = baseTime.AddHours(-2), EventSequence = 100, RecordCounts = new Dictionary<string, long> { { "Events", 10 } } }
    };

    var checkpoints2 = new List<ExportCheckpoint>
    {
      new() { ScheduleName = schedule2, Timestamp = baseTime, EventSequence = 600, RecordCounts = new Dictionary<string, long> { { "Events", 60 } } },
      new() { ScheduleName = schedule2, Timestamp = baseTime.AddHours(-1), EventSequence = 500, RecordCounts = new Dictionary<string, long> { { "Events", 50 } } }
    };

    using var session = _store.LightweightSession();
    session.Store(checkpoints1.ToArray());
    session.Store(checkpoints2.ToArray());
    await session.SaveChangesAsync();

    // Act
    await _service.ForceCompaction();

    // Assert - Both schedules should be handled independently
    using var verifySession = _store.LightweightSession();
    
    var schedule1Remaining = await verifySession.Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == schedule1)
      .CountAsync();
    var schedule2Remaining = await verifySession.Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == schedule2)
      .CountAsync();

    schedule1Remaining.ShouldBe(3); // All 3 within retention limit
    schedule2Remaining.ShouldBe(2); // All 2 within retention limit
  }

  [Fact]
  public async Task ForceCompaction_WithDisabledCompaction_DoesNotDeleteCheckpoints()
  {
    // Arrange - Disable compaction
    var disabledOptions = new AnalyticsOptions
    {
      CheckpointCompaction = new CheckpointCompactionOptions
      {
        EnableCompaction = false,
        RetentionCount = 3,
        CompactionInterval = TimeSpan.FromHours(24)
      }
    };
    _mockOptions.CurrentValue.Returns(disabledOptions);

    var scheduleName = "test-schedule";
    var baseTime = DateTimeOffset.UtcNow.AddDays(-2);
    var checkpoints = CreateTestCheckpoints(scheduleName, 5, baseTime);

    using var session = _store.LightweightSession();
    session.Store(checkpoints.ToArray());
    await session.SaveChangesAsync();

    // Act
    await _service.ForceCompaction();

    // Assert - All checkpoints should remain
    using var verifySession = _store.LightweightSession();
    var remaining = await verifySession.Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == scheduleName)
      .CountAsync();

    remaining.ShouldBe(5); // No deletions when disabled
  }

  [Fact]
  public async Task StartAsync_DoesNotThrow()
  {
    // Act & Assert
    await Should.NotThrowAsync(async () => await _service.StartAsync(CancellationToken.None));
  }

  [Fact]
  public async Task StopAsync_DoesNotThrow()
  {
    // Arrange - Start first
    await _service.StartAsync(CancellationToken.None);

    // Act & Assert
    await Should.NotThrowAsync(async () => await _service.StopAsync(CancellationToken.None));
  }

  private static List<ExportCheckpoint> CreateTestCheckpoints(string scheduleName, int count, DateTimeOffset baseTime)
  {
    var checkpoints = new List<ExportCheckpoint>();

    for (int i = 0; i < count; i++)
    {
      checkpoints.Add(new ExportCheckpoint
      {
        ScheduleName = scheduleName,
        Timestamp = baseTime.AddHours(-i),
        EventSequence = (count - i) * 100,
        RecordCounts = new Dictionary<string, long> { { "Events", (count - i) * 10 } }
      });
    }

    return checkpoints;
  }
}