using System.Collections.Concurrent;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Mocks;

/// <summary>
/// Mock implementation of IEventBuffer for testing
/// </summary>
public class MockEventBuffer : IEventBuffer
{
  private readonly ConcurrentQueue<BufferedEvent> _events = new();
  private readonly int _capacity;

  public MockEventBuffer(int capacity = 1000)
  {
    _capacity = capacity;
  }

  public int Count => _events.Count;
  public int Capacity => _capacity;
  public IBufferMetrics? Metrics => null; // Mock doesn't provide metrics

  public bool TryAdd(BufferedEvent @event)
  {
    if (Count >= Capacity)
    {
      return false;
    }

    _events.Enqueue(@event);
    return true;
  }

  public async Task<IReadOnlyList<BufferedEvent>> TakeBatchAsync(
    int maxSize, 
    TimeSpan timeout, 
    CancellationToken cancellationToken = default)
  {
    var batch = new List<BufferedEvent>();
    var deadline = DateTimeOffset.UtcNow.Add(timeout);

    while (batch.Count < maxSize && DateTimeOffset.UtcNow < deadline)
    {
      if (_events.TryDequeue(out var @event))
      {
        batch.Add(@event);
      }
      else if (timeout > TimeSpan.Zero)
      {
        await Task.Delay(10, cancellationToken);
      }
      else
      {
        break;
      }
    }

    return batch.AsReadOnly();
  }

  public bool TryTake(out BufferedEvent? @event, TimeSpan timeout = default)
  {
    if (_events.TryDequeue(out @event))
    {
      return true;
    }

    if (timeout > TimeSpan.Zero)
    {
      var deadline = DateTimeOffset.UtcNow.Add(timeout);
      while (DateTimeOffset.UtcNow < deadline)
      {
        if (_events.TryDequeue(out @event))
        {
          return true;
        }
        Thread.Sleep(1);
      }
    }

    @event = null;
    return false;
  }

  // Helper methods for testing
  public void Clear()
  {
    while (_events.TryDequeue(out _))
    {
      // Empty the queue
    }
  }

  public void AddRange(IEnumerable<BufferedEvent> events)
  {
    foreach (var @event in events)
    {
      TryAdd(@event);
    }
  }

  /// <summary>
  /// Checks if the buffer should trigger a flush based on configuration
  /// </summary>
  /// <returns>True if a flush should be triggered</returns>
  public bool ShouldTriggerFlush()
  {
    // Mock always returns false unless specifically set
    return false;
  }

  /// <summary>
  /// Marks that a flush was triggered (updates last flush time)
  /// </summary>
  public void MarkFlushTriggered()
  {
    // Mock implementation - no-op
  }
}