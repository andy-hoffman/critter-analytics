using Marten;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Marten.Tracking;

/// <summary>
/// Background service that compacts old checkpoints to prevent unlimited growth
/// </summary>
public class CheckpointCompactionService : BackgroundService
{
  private readonly IDocumentStore _store;
  private readonly CheckpointCompactionOptions _options;
  private readonly ILogger<CheckpointCompactionService> _logger;
  private readonly TimeSpan _interval;

  public CheckpointCompactionService(
    IDocumentStore store,
    IOptions<CheckpointCompactionOptions> options,
    ILogger<CheckpointCompactionService> logger)
  {
    _store = store ?? throw new ArgumentNullException(nameof(store));
    _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _interval = _options.CompactionInterval;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    _logger.LogInformation("Starting checkpoint compaction service with interval {Interval}", _interval);

    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        await Task.Delay(_interval, stoppingToken);
        await CompactCheckpoints(stoppingToken);
      }
      catch (OperationCanceledException)
      {
        // Expected when cancellation is requested
        break;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error during checkpoint compaction");
        // Continue running despite errors
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
      }
    }

    _logger.LogInformation("Checkpoint compaction service stopping");
  }

  private async Task CompactCheckpoints(CancellationToken cancellationToken)
  {
    _logger.LogDebug("Starting checkpoint compaction");

    using var session = _store.LightweightSession();

    // Get all unique schedule names
    var scheduleNames = await session
      .Query<ExportCheckpoint>()
      .Select(c => c.ScheduleName)
      .Distinct()
      .ToListAsync(cancellationToken);

    foreach (var scheduleName in scheduleNames)
    {
      await CompactScheduleCheckpoints(session, scheduleName, cancellationToken);
    }

    await session.SaveChangesAsync(cancellationToken);
    _logger.LogInformation("Completed checkpoint compaction for {Count} schedules", scheduleNames.Count);
  }

  private async Task CompactScheduleCheckpoints(
    IDocumentSession session,
    string scheduleName,
    CancellationToken cancellationToken)
  {
    try
    {
      // Get all checkpoints for this schedule
      var checkpoints = await session
        .Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == scheduleName)
        .OrderByDescending(c => c.Timestamp)
        .ToListAsync(cancellationToken);

      if (checkpoints.Count <= _options.RetainCheckpointsPerSchedule)
      {
        _logger.LogDebug(
          "Schedule {ScheduleName} has {Count} checkpoints, below retention limit of {Limit}",
          scheduleName, checkpoints.Count, _options.RetainCheckpointsPerSchedule);
        return;
      }

      // Identify checkpoints to keep and remove
      var toKeep = new HashSet<Guid>();
      var toRemove = new List<ExportCheckpoint>();

      // Always keep the most recent checkpoints
      var recentCheckpoints = checkpoints.Take(_options.RetainCheckpointsPerSchedule).ToList();
      foreach (var checkpoint in recentCheckpoints)
      {
        toKeep.Add(checkpoint.Id);
      }

      // Keep checkpoints needed for recovery (within recovery window)
      var recoveryThreshold = DateTimeOffset.UtcNow.Subtract(_options.RecoveryWindow);
      foreach (var checkpoint in checkpoints.Where(c => c.Timestamp >= recoveryThreshold))
      {
        toKeep.Add(checkpoint.Id);
      }

      // Keep checkpoints at important boundaries (daily, weekly)
      if (_options.PreserveDailyCheckpoints)
      {
        var dailyCheckpoints = checkpoints
          .GroupBy(c => c.Timestamp.Date)
          .Select(g => g.First())
          .Where(c => c.Timestamp >= DateTimeOffset.UtcNow.Subtract(_options.DailyCheckpointRetention));

        foreach (var checkpoint in dailyCheckpoints)
        {
          toKeep.Add(checkpoint.Id);
        }
      }

      // Identify checkpoints to remove
      foreach (var checkpoint in checkpoints)
      {
        if (!toKeep.Contains(checkpoint.Id))
        {
          toRemove.Add(checkpoint);
        }
      }

      if (toRemove.Count == 0)
      {
        _logger.LogDebug("No checkpoints to remove for schedule {ScheduleName}", scheduleName);
        return;
      }

      // Remove old checkpoints
      foreach (var checkpoint in toRemove)
      {
        session.Delete(checkpoint);
      }

      // Raise compaction event for audit trail
      var compactionEvent = new CheckpointCompactedEvent(
        scheduleName,
        toKeep.Count,
        toRemove.Count,
        DateTimeOffset.UtcNow);

      session.Events.Append(Guid.NewGuid(), compactionEvent);

      _logger.LogInformation(
        "Compacted schedule {ScheduleName}: kept {KeptCount}, removed {RemovedCount} checkpoints",
        scheduleName, toKeep.Count, toRemove.Count);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to compact checkpoints for schedule {ScheduleName}", scheduleName);
      // Don't rethrow - continue with other schedules
    }
  }
}

/// <summary>
/// Configuration options for checkpoint compaction
/// </summary>
public class CheckpointCompactionOptions
{
  /// <summary>
  /// How often to run compaction
  /// </summary>
  public TimeSpan CompactionInterval { get; set; } = TimeSpan.FromHours(6);

  /// <summary>
  /// Number of checkpoints to retain per schedule
  /// </summary>
  public int RetainCheckpointsPerSchedule { get; set; } = 100;

  /// <summary>
  /// Time window for recovery - checkpoints within this window are always kept
  /// </summary>
  public TimeSpan RecoveryWindow { get; set; } = TimeSpan.FromDays(7);

  /// <summary>
  /// Whether to preserve daily checkpoint boundaries
  /// </summary>
  public bool PreserveDailyCheckpoints { get; set; } = true;

  /// <summary>
  /// How long to retain daily checkpoints
  /// </summary>
  public TimeSpan DailyCheckpointRetention { get; set; } = TimeSpan.FromDays(30);

  /// <summary>
  /// Maximum number of checkpoints to delete in a single batch
  /// </summary>
  public int MaxDeleteBatchSize { get; set; } = 1000;
}