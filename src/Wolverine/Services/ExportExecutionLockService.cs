using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Service to prevent concurrent execution of the same scheduled export
/// </summary>
public class ExportExecutionLockService
{
  private readonly ILogger<ExportExecutionLockService> _logger;
  private readonly Dictionary<string, ExecutionLock> _locks = new();
  private readonly object _lockObject = new object();

  public ExportExecutionLockService(ILogger<ExportExecutionLockService> logger)
  {
    _logger = logger;
  }

  /// <summary>
  /// Try to acquire an execution lock for a schedule
  /// </summary>
  /// <param name="scheduleName">Name of the schedule</param>
  /// <param name="executionId">Unique identifier for this execution</param>
  /// <returns>True if lock was acquired, false if already locked</returns>
  public Task<bool> TryAcquireLock(string scheduleName, string executionId)
  {
    lock (_lockObject)
    {
      // Clean up expired locks
      CleanupExpiredLocks();

      if (_locks.TryGetValue(scheduleName, out var existingLock))
      {
        if (!existingLock.IsExpired())
        {
          _logger.LogDebug("Schedule {ScheduleName} is already locked by execution {ExistingExecutionId} (expires: {ExpiresAt})",
            scheduleName, existingLock.ExecutionId, existingLock.ExpiresAt);
          return Task.FromResult(false);
        }
        else
        {
          _logger.LogWarning("Removing expired lock for schedule {ScheduleName} (was held by {ExpiredExecutionId})",
            scheduleName, existingLock.ExecutionId);
          _locks.Remove(scheduleName);
        }
      }

      // Acquire new lock
      var lockDuration = TimeSpan.FromHours(6); // Maximum expected export duration
      var newLock = new ExecutionLock(executionId, DateTimeOffset.UtcNow.Add(lockDuration));
      _locks[scheduleName] = newLock;

      _logger.LogDebug("Acquired execution lock for schedule {ScheduleName} by execution {ExecutionId} (expires: {ExpiresAt})",
        scheduleName, executionId, newLock.ExpiresAt);

      return Task.FromResult(true);
    }
  }

  /// <summary>
  /// Release an execution lock
  /// </summary>
  /// <param name="scheduleName">Name of the schedule</param>
  /// <param name="executionId">Execution ID that should match the lock holder</param>
  public async Task ReleaseLock(string scheduleName, string executionId)
  {
    lock (_lockObject)
    {
      if (_locks.TryGetValue(scheduleName, out var existingLock))
      {
        if (existingLock.ExecutionId == executionId)
        {
          _locks.Remove(scheduleName);
          _logger.LogDebug("Released execution lock for schedule {ScheduleName} by execution {ExecutionId}",
            scheduleName, executionId);
        }
        else
        {
          _logger.LogWarning("Cannot release lock for schedule {ScheduleName} - execution {ExecutionId} does not match lock holder {LockHolder}",
            scheduleName, executionId, existingLock.ExecutionId);
        }
      }
      else
      {
        _logger.LogDebug("No lock found to release for schedule {ScheduleName} by execution {ExecutionId}",
          scheduleName, executionId);
      }
    }

    await Task.CompletedTask;
  }

  /// <summary>
  /// Check if a schedule is currently locked
  /// </summary>
  public bool IsLocked(string scheduleName)
  {
    lock (_lockObject)
    {
      if (_locks.TryGetValue(scheduleName, out var existingLock))
      {
        if (!existingLock.IsExpired())
        {
          return true;
        }
        else
        {
          // Clean up expired lock
          _locks.Remove(scheduleName);
        }
      }

      return false;
    }
  }

  /// <summary>
  /// Get information about current locks
  /// </summary>
  public List<ExecutionLockInfo> GetCurrentLocks()
  {
    lock (_lockObject)
    {
      CleanupExpiredLocks();

      return _locks.Select(kvp => new ExecutionLockInfo
      {
        ScheduleName = kvp.Key,
        ExecutionId = kvp.Value.ExecutionId,
        AcquiredAt = kvp.Value.AcquiredAt,
        ExpiresAt = kvp.Value.ExpiresAt,
        IsExpired = kvp.Value.IsExpired()
      }).ToList();
    }
  }

  /// <summary>
  /// Force release a lock (for administrative purposes)
  /// </summary>
  public bool ForceReleaseLock(string scheduleName, string? reason = null)
  {
    lock (_lockObject)
    {
      if (_locks.TryGetValue(scheduleName, out var existingLock))
      {
        _locks.Remove(scheduleName);
        
        _logger.LogWarning("Force released execution lock for schedule {ScheduleName} (was held by {ExecutionId}). Reason: {Reason}",
          scheduleName, existingLock.ExecutionId, reason ?? "Administrative action");
        
        return true;
      }

      return false;
    }
  }

  private void CleanupExpiredLocks()
  {
    var expiredSchedules = _locks
      .Where(kvp => kvp.Value.IsExpired())
      .Select(kvp => kvp.Key)
      .ToList();

    foreach (var scheduleName in expiredSchedules)
    {
      var expiredLock = _locks[scheduleName];
      _locks.Remove(scheduleName);
      
      _logger.LogInformation("Cleaned up expired lock for schedule {ScheduleName} (was held by {ExecutionId}, expired at {ExpiredAt})",
        scheduleName, expiredLock.ExecutionId, expiredLock.ExpiresAt);
    }
  }
}

/// <summary>
/// Represents an execution lock
/// </summary>
internal class ExecutionLock
{
  public string ExecutionId { get; }
  public DateTimeOffset AcquiredAt { get; }
  public DateTimeOffset ExpiresAt { get; }

  public ExecutionLock(string executionId, DateTimeOffset expiresAt)
  {
    ExecutionId = executionId;
    AcquiredAt = DateTimeOffset.UtcNow;
    ExpiresAt = expiresAt;
  }

  public bool IsExpired() => DateTimeOffset.UtcNow > ExpiresAt;
}

/// <summary>
/// Information about an execution lock for monitoring
/// </summary>
public class ExecutionLockInfo
{
  public required string ScheduleName { get; set; }
  public required string ExecutionId { get; set; }
  public DateTimeOffset AcquiredAt { get; set; }
  public DateTimeOffset ExpiresAt { get; set; }
  public bool IsExpired { get; set; }
  public TimeSpan Age => DateTimeOffset.UtcNow - AcquiredAt;
  public TimeSpan TimeToExpiry => ExpiresAt - DateTimeOffset.UtcNow;
}