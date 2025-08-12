using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Buffering;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Memory-efficient buffer for events awaiting real-time export
/// </summary>
public interface IEventBuffer
{
  /// <summary>
  /// Current number of events in the buffer
  /// </summary>
  int Count { get; }

  /// <summary>
  /// Maximum capacity of the buffer
  /// </summary>
  int Capacity { get; }

  /// <summary>
  /// Buffer metrics for monitoring
  /// </summary>
  IBufferMetrics? Metrics { get; }

  /// <summary>
  /// Buffer utilization as a percentage (0.0 to 1.0)
  /// </summary>
  double Utilization => Capacity > 0 ? (double)Count / Capacity : 0.0;

  /// <summary>
  /// Attempts to add an event to the buffer
  /// </summary>
  /// <param name="event">The event to add</param>
  /// <returns>True if the event was added, false if the buffer is full</returns>
  bool TryAdd(BufferedEvent @event);

  /// <summary>
  /// Takes a batch of events from the buffer
  /// </summary>
  /// <param name="maxSize">Maximum number of events to take</param>
  /// <param name="timeout">Maximum time to wait for events</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>List of events taken from the buffer</returns>
  Task<IReadOnlyList<BufferedEvent>> TakeBatchAsync(
    int maxSize, 
    TimeSpan timeout, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Attempts to take a single event from the buffer
  /// </summary>
  /// <param name="event">The event that was taken</param>
  /// <param name="timeout">Maximum time to wait</param>
  /// <returns>True if an event was taken, false otherwise</returns>
  bool TryTake(out BufferedEvent? @event, TimeSpan timeout = default);

  /// <summary>
  /// Checks if the buffer should trigger a flush based on configuration
  /// </summary>
  /// <returns>True if a flush should be triggered</returns>
  bool ShouldTriggerFlush();

  /// <summary>
  /// Marks that a flush was triggered (updates last flush time)
  /// </summary>
  void MarkFlushTriggered();
}