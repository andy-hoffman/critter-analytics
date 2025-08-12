using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Tracking;

public class InMemoryExportStateTracker : IExportStateTracker
{
  private readonly ConcurrentDictionary<string, List<ExportCheckpoint>> _checkpoints;
  private readonly ILogger<InMemoryExportStateTracker> _logger;
  private readonly object _lock = new();

  public InMemoryExportStateTracker(ILogger<InMemoryExportStateTracker> logger)
  {
    _checkpoints = new ConcurrentDictionary<string, List<ExportCheckpoint>>();
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  public Task<ExportCheckpoint?> GetLastCheckpoint(string scheduleName, CancellationToken cancellationToken = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(scheduleName);

    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (_lock)
      {
        var latest = checkpoints.OrderByDescending(c => c.Timestamp).FirstOrDefault();
        if (latest != null)
        {
          _logger.LogDebug("Retrieved in-memory checkpoint for schedule {ScheduleName} at {Timestamp}",
            scheduleName, latest.Timestamp);
        }
        else
        {
          _logger.LogDebug("No in-memory checkpoint found for schedule {ScheduleName}", scheduleName);
        }
        
        return Task.FromResult(latest);
      }
    }

    _logger.LogDebug("No checkpoint history found for schedule {ScheduleName}", scheduleName);
    return Task.FromResult<ExportCheckpoint?>(null);
  }

  public Task SaveCheckpoint(ExportCheckpoint checkpoint, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(checkpoint);
    ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint.ScheduleName);

    // Set ID if not already set
    if (checkpoint.Id == Guid.Empty)
    {
      checkpoint.Id = Guid.NewGuid();
    }

    lock (_lock)
    {
      var checkpoints = _checkpoints.GetOrAdd(checkpoint.ScheduleName, _ => new List<ExportCheckpoint>());
      
      // Check if we already have a checkpoint at this timestamp
      var existingIndex = checkpoints.FindIndex(c => c.Timestamp == checkpoint.Timestamp);
      if (existingIndex >= 0)
      {
        // Replace existing checkpoint
        checkpoints[existingIndex] = checkpoint;
        _logger.LogDebug("Updated existing checkpoint for schedule {ScheduleName} at {Timestamp}",
          checkpoint.ScheduleName, checkpoint.Timestamp);
      }
      else
      {
        // Add new checkpoint
        checkpoints.Add(checkpoint);
        _logger.LogDebug("Added new checkpoint for schedule {ScheduleName} at {Timestamp}",
          checkpoint.ScheduleName, checkpoint.Timestamp);
      }
    }

    return Task.CompletedTask;
  }

  public Task<IReadOnlyList<ExportCheckpoint>> GetHistory(string scheduleName, int count = 10, CancellationToken cancellationToken = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(scheduleName);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (_lock)
      {
        var history = checkpoints
          .OrderByDescending(c => c.Timestamp)
          .Take(count)
          .ToList();

        _logger.LogDebug("Retrieved {Count} in-memory checkpoint history entries for schedule {ScheduleName}",
          history.Count, scheduleName);

        return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(history);
      }
    }

    _logger.LogDebug("No checkpoint history found for schedule {ScheduleName}", scheduleName);
    return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(Array.Empty<ExportCheckpoint>());
  }

  public void Clear()
  {
    lock (_lock)
    {
      _checkpoints.Clear();
      _logger.LogDebug("Cleared all in-memory checkpoints");
    }
  }

  public void ClearSchedule(string scheduleName)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(scheduleName);

    lock (_lock)
    {
      if (_checkpoints.TryRemove(scheduleName, out var removed))
      {
        _logger.LogDebug("Cleared {Count} checkpoints for schedule {ScheduleName}",
          removed.Count, scheduleName);
      }
    }
  }

  public int GetCheckpointCount(string? scheduleName = null)
  {
    if (string.IsNullOrWhiteSpace(scheduleName))
    {
      lock (_lock)
      {
        return _checkpoints.Values.Sum(list => list.Count);
      }
    }

    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (_lock)
      {
        return checkpoints.Count;
      }
    }

    return 0;
  }
}