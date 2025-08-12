using System.Collections.Concurrent;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Marten.Tracking;

/// <summary>
/// In-memory implementation of export state tracking for testing
/// </summary>
public class InMemoryExportStateTracker : IExportStateTracker
{
  private readonly ConcurrentDictionary<string, List<ExportCheckpoint>> _checkpoints = new();
  private readonly object _lockObject = new();

  public Task<ExportCheckpoint?> GetLastCheckpoint(
    string scheduleName,
    CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(scheduleName))
      throw new ArgumentException("Schedule name cannot be null or empty", nameof(scheduleName));

    cancellationToken.ThrowIfCancellationRequested();

    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (_lockObject)
      {
        var latest = checkpoints
          .OrderByDescending(c => c.Timestamp)
          .ThenByDescending(c => c.EventSequence)
          .FirstOrDefault();
        return Task.FromResult(latest);
      }
    }

    return Task.FromResult<ExportCheckpoint?>(null);
  }

  public Task SaveCheckpoint(
    ExportCheckpoint checkpoint,
    CancellationToken cancellationToken = default)
  {
    if (checkpoint == null)
      throw new ArgumentNullException(nameof(checkpoint));

    cancellationToken.ThrowIfCancellationRequested();

    _checkpoints.AddOrUpdate(
      checkpoint.ScheduleName,
      new List<ExportCheckpoint> { checkpoint },
      (key, existing) =>
      {
        lock (_lockObject)
        {
          // Check for duplicates (same timestamp)
          if (existing.Any(c => c.Timestamp == checkpoint.Timestamp))
          {
            // Simulate the behavior of the Marten implementation
            return existing;
          }

          var updated = new List<ExportCheckpoint>(existing) { checkpoint };
          return updated;
        }
      });

    return Task.CompletedTask;
  }

  public Task<IReadOnlyList<ExportCheckpoint>> GetHistory(
    string scheduleName,
    int count = 10,
    CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(scheduleName))
      throw new ArgumentException("Schedule name cannot be null or empty", nameof(scheduleName));

    if (count <= 0)
      throw new ArgumentOutOfRangeException(nameof(count), "Count must be greater than 0");

    cancellationToken.ThrowIfCancellationRequested();

    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (_lockObject)
      {
        var history = checkpoints
          .OrderByDescending(c => c.Timestamp)
          .ThenByDescending(c => c.EventSequence)
          .Take(count)
          .ToList();
        return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(history);
      }
    }

    return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(new List<ExportCheckpoint>());
  }

  /// <summary>
  /// Clear all checkpoints - useful for testing
  /// </summary>
  public void Clear()
  {
    _checkpoints.Clear();
  }

  /// <summary>
  /// Get all checkpoints for a schedule - useful for testing
  /// </summary>
  public IReadOnlyList<ExportCheckpoint> GetAll(string scheduleName)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      lock (_lockObject)
      {
        return checkpoints.ToList();
      }
    }
    return new List<ExportCheckpoint>();
  }

  /// <summary>
  /// Simulate concurrent access for testing - FIXED: Proper async pattern without Task.Run
  /// </summary>
  public async Task SimulateConcurrentWrites(
    string scheduleName,
    int numberOfWrites,
    CancellationToken cancellationToken = default)
  {
    var baseTime = DateTime.UtcNow;
    var semaphore = new SemaphoreSlim(Environment.ProcessorCount); // Limit concurrency

    // FIXED: Use proper async enumerable processing instead of Task.Run
    // This avoids thread pool starvation and provides better resource management
    var tasks = Enumerable.Range(0, numberOfWrites)
      .Select(async index =>
      {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
          // Simulate variable processing time without blocking threads
          await Task.Delay(Random.Shared.Next(0, 10), cancellationToken);
          await SaveCheckpoint(new ExportCheckpoint
          {
            ScheduleName = scheduleName,
            Timestamp = baseTime.AddMinutes(index),
            EventSequence = index * 1000,
            RecordCounts = new Dictionary<string, long> { { "test", index } }
          }, cancellationToken);
        }
        finally
        {
          semaphore.Release();
        }
      });

    await Task.WhenAll(tasks);
    semaphore.Dispose();
  }
}