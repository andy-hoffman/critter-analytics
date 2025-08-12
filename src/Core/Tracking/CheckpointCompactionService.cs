using Marten;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Tracking;

public class CheckpointCompactionService : BackgroundService
{
  private readonly IDocumentStore _documentStore;
  private readonly IOptionsMonitor<AnalyticsOptions> _options;
  private readonly ILogger<CheckpointCompactionService> _logger;
  private readonly TimeSpan _defaultInterval = TimeSpan.FromHours(1);
  private readonly int _defaultRetentionCount = 10;

  public CheckpointCompactionService(
    IDocumentStore documentStore,
    IOptionsMonitor<AnalyticsOptions> options,
    ILogger<CheckpointCompactionService> logger)
  {
    _documentStore = documentStore ?? throw new ArgumentNullException(nameof(documentStore));
    _options = options ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    _logger.LogInformation("Starting checkpoint compaction service");

    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        var interval = _options.CurrentValue.CheckpointCompaction?.CompactionInterval ?? _defaultInterval;
        await Task.Delay(interval, stoppingToken);

        if (stoppingToken.IsCancellationRequested)
          break;

        await CompactCheckpoints();
      }
      catch (OperationCanceledException)
      {
        // Expected when cancellation is requested
        break;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error during checkpoint compaction");
        
        // Wait a bit before retrying to avoid tight error loops
        try
        {
          await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
        catch (OperationCanceledException)
        {
          break;
        }
      }
    }

    _logger.LogInformation("Checkpoint compaction service stopped");
  }

  private async Task CompactCheckpoints()
  {
    var compactionOptions = _options.CurrentValue.CheckpointCompaction;
    if (compactionOptions?.EnableCompaction != true)
    {
      _logger.LogDebug("Checkpoint compaction is disabled");
      return;
    }

    var retentionCount = compactionOptions.RetentionCount ?? _defaultRetentionCount;
    _logger.LogDebug("Starting checkpoint compaction with retention count {RetentionCount}", retentionCount);

    using var session = _documentStore.LightweightSession();
    
    try
    {
      // Get all distinct schedule names
      var scheduleNames = await session.Query<ExportCheckpoint>()
        .Select(c => c.ScheduleName)
        .Distinct()
        .ToListAsync();

      var totalDeleted = 0;

      foreach (var scheduleName in scheduleNames)
      {
        var deleted = await CompactScheduleCheckpoints(session, scheduleName, retentionCount);
        totalDeleted += deleted;
      }

      if (totalDeleted > 0)
      {
        await session.SaveChangesAsync();
        _logger.LogInformation("Checkpoint compaction completed. Deleted {TotalDeleted} old checkpoints across {ScheduleCount} schedules",
          totalDeleted, scheduleNames.Count);
      }
      else
      {
        _logger.LogDebug("No checkpoints needed compaction");
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to compact checkpoints");
      throw;
    }
  }

  private async Task<int> CompactScheduleCheckpoints(IDocumentSession session, string scheduleName, int retentionCount)
  {
    try
    {
      // Get all checkpoints for this schedule, ordered by timestamp desc
      var allCheckpoints = await session.Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == scheduleName)
        .OrderByDescending(c => c.Timestamp)
        .ToListAsync();

      if (allCheckpoints.Count <= retentionCount)
      {
        _logger.LogDebug("Schedule {ScheduleName} has {Count} checkpoints, no compaction needed",
          scheduleName, allCheckpoints.Count);
        return 0;
      }

      // Keep the most recent checkpoints, delete the rest
      var checkpointsToDelete = allCheckpoints.Skip(retentionCount).ToList();
      
      // Safety check: never delete all checkpoints
      if (checkpointsToDelete.Count >= allCheckpoints.Count)
      {
        _logger.LogWarning("Attempted to delete all checkpoints for schedule {ScheduleName}, aborting compaction",
          scheduleName);
        return 0;
      }

      // Additional safety: never delete checkpoints newer than a minimum age
      var minimumAge = TimeSpan.FromHours(24);
      var safeToDelete = checkpointsToDelete.Where(c => DateTime.UtcNow - c.Timestamp > minimumAge).ToList();

      if (safeToDelete.Count != checkpointsToDelete.Count)
      {
        _logger.LogDebug("Skipped {SkippedCount} recent checkpoints for schedule {ScheduleName} due to minimum age requirement",
          checkpointsToDelete.Count - safeToDelete.Count, scheduleName);
      }

      foreach (var checkpoint in safeToDelete)
      {
        session.Delete(checkpoint);
      }

      _logger.LogDebug("Marked {DeletedCount} old checkpoints for deletion for schedule {ScheduleName}",
        safeToDelete.Count, scheduleName);

      return safeToDelete.Count;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to compact checkpoints for schedule {ScheduleName}", scheduleName);
      throw;
    }
  }

  public async Task ForceCompaction()
  {
    _logger.LogInformation("Forcing checkpoint compaction");
    await CompactCheckpoints();
  }
}

public class CheckpointCompactionOptions
{
  public bool EnableCompaction { get; set; } = true;
  public TimeSpan? CompactionInterval { get; set; } = TimeSpan.FromHours(1);
  public int? RetentionCount { get; set; } = 10;
}