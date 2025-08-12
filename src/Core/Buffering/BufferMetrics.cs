using System;
using System.Threading;
using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.Core.Buffering
{
  /// <summary>
  /// Thread-safe metrics tracking for buffer operations
  /// </summary>
  public class BufferMetrics : IBufferMetrics
  {
    private long _itemsAdded;
    private long _itemsDropped;
    private long _itemsTaken;
    private long _batchesTaken;
    private long _totalWaitTimeMs;
    private long _peakSize;
    private long _currentSize;
    
    /// <summary>
    /// Total number of items successfully added to the buffer
    /// </summary>
    public long ItemsAdded => Interlocked.Read(ref _itemsAdded);
    
    /// <summary>
    /// Total number of items dropped due to buffer being full
    /// </summary>
    public long ItemsDropped => Interlocked.Read(ref _itemsDropped);
    
    /// <summary>
    /// Total number of items taken from the buffer
    /// </summary>
    public long ItemsTaken => Interlocked.Read(ref _itemsTaken);
    
    /// <summary>
    /// Total number of batches taken from the buffer
    /// </summary>
    public long BatchesTaken => Interlocked.Read(ref _batchesTaken);
    
    /// <summary>
    /// Total wait time in milliseconds for all operations
    /// </summary>
    public long TotalWaitTimeMs => Interlocked.Read(ref _totalWaitTimeMs);
    
    /// <summary>
    /// Peak buffer size observed
    /// </summary>
    public long PeakSize => Interlocked.Read(ref _peakSize);
    
    /// <summary>
    /// Current number of items in the buffer
    /// </summary>
    public long CurrentSize => Interlocked.Read(ref _currentSize);
    
    /// <summary>
    /// Average wait time per operation in milliseconds
    /// </summary>
    public double AverageWaitTimeMs
    {
      get
      {
        var total = ItemsAdded + ItemsTaken;
        return total > 0 ? (double)TotalWaitTimeMs / total : 0;
      }
    }
    
    /// <summary>
    /// Drop rate as a percentage
    /// </summary>
    public double DropRate
    {
      get
      {
        var attempted = ItemsAdded + ItemsDropped;
        return attempted > 0 ? (double)ItemsDropped / attempted * 100 : 0;
      }
    }
    
    /// <summary>
    /// Average batch size
    /// </summary>
    public double AverageBatchSize
    {
      get
      {
        var batches = BatchesTaken;
        return batches > 0 ? (double)ItemsTaken / batches : 0;
      }
    }
    
    public void IncrementAdded()
    {
      Interlocked.Increment(ref _itemsAdded);
      UpdateCurrentSize(1);
    }
    
    public void IncrementDropped()
    {
      Interlocked.Increment(ref _itemsDropped);
    }
    
    public void IncrementTaken(int count = 1)
    {
      Interlocked.Add(ref _itemsTaken, count);
      UpdateCurrentSize(-count);
    }
    
    public void IncrementBatchesTaken()
    {
      Interlocked.Increment(ref _batchesTaken);
    }
    
    public void AddWaitTime(long milliseconds)
    {
      Interlocked.Add(ref _totalWaitTimeMs, milliseconds);
    }
    
    private void UpdateCurrentSize(int delta)
    {
      var newSize = Interlocked.Add(ref _currentSize, delta);
      
      // Update peak size if necessary
      long currentPeak;
      do
      {
        currentPeak = _peakSize;
        if (newSize <= currentPeak) break;
      } while (Interlocked.CompareExchange(ref _peakSize, newSize, currentPeak) != currentPeak);
    }
    
    public void Reset()
    {
      Interlocked.Exchange(ref _itemsAdded, 0);
      Interlocked.Exchange(ref _itemsDropped, 0);
      Interlocked.Exchange(ref _itemsTaken, 0);
      Interlocked.Exchange(ref _batchesTaken, 0);
      Interlocked.Exchange(ref _totalWaitTimeMs, 0);
      Interlocked.Exchange(ref _peakSize, _currentSize);
    }
    
    public BufferMetricsSnapshot GetSnapshot()
    {
      return new BufferMetricsSnapshot
      {
        ItemsAdded = ItemsAdded,
        ItemsDropped = ItemsDropped,
        ItemsTaken = ItemsTaken,
        BatchesTaken = BatchesTaken,
        TotalWaitTimeMs = TotalWaitTimeMs,
        PeakSize = PeakSize,
        CurrentSize = CurrentSize,
        DropRate = DropRate,
        AverageWaitTimeMs = AverageWaitTimeMs,
        AverageBatchSize = AverageBatchSize,
        Timestamp = DateTime.UtcNow
      };
    }
  }
  
  /// <summary>
  /// Immutable snapshot of buffer metrics at a point in time
  /// </summary>
  public class BufferMetricsSnapshot
  {
    public long ItemsAdded { get; init; }
    public long ItemsDropped { get; init; }
    public long ItemsTaken { get; init; }
    public long BatchesTaken { get; init; }
    public long TotalWaitTimeMs { get; init; }
    public long PeakSize { get; init; }
    public long CurrentSize { get; init; }
    public double DropRate { get; init; }
    public double AverageWaitTimeMs { get; init; }
    public double AverageBatchSize { get; init; }
    public DateTime Timestamp { get; init; }
  }
}