using Critter.Analytics.Core.Buffering;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Interface for buffer metrics to enable mocking in tests
/// </summary>
public interface IBufferMetrics
{
  /// <summary>
  /// Total number of items successfully added to the buffer
  /// </summary>
  long ItemsAdded { get; }
  
  /// <summary>
  /// Total number of items dropped due to buffer being full
  /// </summary>
  long ItemsDropped { get; }
  
  /// <summary>
  /// Total number of items taken from the buffer
  /// </summary>
  long ItemsTaken { get; }
  
  /// <summary>
  /// Total number of batches taken from the buffer
  /// </summary>
  long BatchesTaken { get; }
  
  /// <summary>
  /// Total wait time in milliseconds for all operations
  /// </summary>
  long TotalWaitTimeMs { get; }
  
  /// <summary>
  /// Peak buffer size observed
  /// </summary>
  long PeakSize { get; }
  
  /// <summary>
  /// Current number of items in the buffer
  /// </summary>
  long CurrentSize { get; }
  
  /// <summary>
  /// Average wait time per operation in milliseconds
  /// </summary>
  double AverageWaitTimeMs { get; }
  
  /// <summary>
  /// Drop rate as a percentage
  /// </summary>
  double DropRate { get; }
  
  /// <summary>
  /// Average batch size
  /// </summary>
  double AverageBatchSize { get; }
  
  /// <summary>
  /// Gets a snapshot of current metrics
  /// </summary>
  BufferMetricsSnapshot GetSnapshot();
  
  /// <summary>
  /// Increment the count of items added
  /// </summary>
  void IncrementAdded();
  
  /// <summary>
  /// Increment the count of items dropped
  /// </summary>
  void IncrementDropped();
  
  /// <summary>
  /// Increment the count of items taken
  /// </summary>
  void IncrementTaken(int count = 1);
  
  /// <summary>
  /// Increment the count of batches taken
  /// </summary>
  void IncrementBatchesTaken();
  
  /// <summary>
  /// Add wait time to the total
  /// </summary>
  void AddWaitTime(long milliseconds);
  
  /// <summary>
  /// Reset all metrics
  /// </summary>
  void Reset();
}