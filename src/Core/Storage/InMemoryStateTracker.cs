using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Storage;

public class InMemoryStateTracker : IExportStateTracker
{
  private readonly ConcurrentDictionary<string, List<ExportCheckpoint>> _checkpoints = new();
  private readonly ILogger<InMemoryStateTracker> _logger;
  
  public InMemoryStateTracker(ILogger<InMemoryStateTracker> logger)
  {
    _logger = logger;
  }
  
  public Task<ExportCheckpoint?> GetLastCheckpoint(
    string scheduleName,
    CancellationToken cancellationToken = default)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (checkpoints) // Ensure thread safety when reading
      {
        var lastCheckpoint = checkpoints.OrderByDescending(c => c.Timestamp).FirstOrDefault();
        return Task.FromResult<ExportCheckpoint?>(lastCheckpoint);
      }
    }
    
    return Task.FromResult<ExportCheckpoint?>(null);
  }
  
  public Task SaveCheckpoint(
    ExportCheckpoint checkpoint,
    CancellationToken cancellationToken = default)
  {
    _checkpoints.AddOrUpdate(
      checkpoint.ScheduleName,
      new List<ExportCheckpoint> { checkpoint },
      (key, existing) =>
      {
        lock (existing) // Ensure thread safety when modifying
        {
          existing.Add(checkpoint);
          // Keep only last 100 checkpoints per schedule
          if (existing.Count > 100)
          {
            existing.RemoveRange(0, existing.Count - 100);
          }
        }
        return existing;
      });
    
    _logger.LogDebug(
      "Saved checkpoint for schedule {ScheduleName} at {Timestamp} with EventSequence {EventSequence}",
      checkpoint.ScheduleName,
      checkpoint.Timestamp,
      checkpoint.EventSequence);
    
    return Task.CompletedTask;
  }
  
  public Task<IReadOnlyList<ExportCheckpoint>> GetHistory(
    string scheduleName,
    int count = 10,
    CancellationToken cancellationToken = default)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      var history = checkpoints
        .OrderByDescending(c => c.Timestamp)
        .Take(count)
        .ToList();
      
      return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(history);
    }
    
    return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(new List<ExportCheckpoint>());
  }
  
  public Task<bool> ExistsAsync(
    string scheduleName,
    DateTimeOffset timestamp,
    CancellationToken cancellationToken = default)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      var exists = checkpoints.Any(c => c.Timestamp == timestamp);
      return Task.FromResult(exists);
    }
    
    return Task.FromResult(false);
  }
  
  public Task DeleteCheckpoint(
    string scheduleName,
    DateTimeOffset timestamp,
    CancellationToken cancellationToken = default)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      checkpoints.RemoveAll(c => c.Timestamp == timestamp);
      _logger.LogDebug(
        "Deleted checkpoint for schedule {ScheduleName} at {Timestamp}",
        scheduleName,
        timestamp);
    }
    
    return Task.CompletedTask;
  }
  
  public Task Clear(CancellationToken cancellationToken = default)
  {
    _checkpoints.Clear();
    _logger.LogDebug("Cleared all checkpoints");
    return Task.CompletedTask;
  }
}