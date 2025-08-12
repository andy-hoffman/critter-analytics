using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.RealTime;

/// <summary>
/// Processes events into optimized micro-batches for writing
/// </summary>
public class MicroBatchProcessor
{
  private readonly IPartitionStrategy _partitionStrategy;
  private readonly ILogger<MicroBatchProcessor> _logger;
  private readonly int _maxBatchSize;
  private readonly long _maxBatchBytes;

  public MicroBatchProcessor(
    IPartitionStrategy partitionStrategy,
    ILogger<MicroBatchProcessor> logger,
    int maxBatchSize = 10000,
    long maxBatchBytes = 50 * 1024 * 1024) // 50MB default
  {
    _partitionStrategy = partitionStrategy;
    _logger = logger;
    _maxBatchSize = maxBatchSize;
    _maxBatchBytes = maxBatchBytes;
  }

  /// <summary>
  /// Process a batch of events into optimized micro-batches grouped by partition
  /// </summary>
  public virtual Task<List<MicroBatch>> ProcessBatch(
    List<BufferedEvent> events,
    CancellationToken cancellationToken = default)
  {
    if (!events.Any())
    {
      return Task.FromResult(new List<MicroBatch>());
    }

    var microBatches = new List<MicroBatch>();
    
    // Group events by partition path
    var partitionGroups = events.GroupBy(e => GetPartitionPath(e));
    
    foreach (var group in partitionGroups)
    {
      var partitionPath = group.Key;
      var partitionEvents = group.ToList();
      
      // Split large partitions into multiple micro-batches
      var batches = SplitIntoMicroBatches(partitionEvents, partitionPath);
      microBatches.AddRange(batches);
    }

    _logger.LogDebug("Processed {EventCount} events into {BatchCount} micro-batches",
      events.Count, microBatches.Count);

    return Task.FromResult(microBatches);
  }

  /// <summary>
  /// Split events for a partition into size-appropriate micro-batches
  /// </summary>
  private List<MicroBatch> SplitIntoMicroBatches(
    List<BufferedEvent> events,
    string partitionPath)
  {
    var microBatches = new List<MicroBatch>();
    var currentBatch = new List<BufferedEvent>();
    var currentSize = 0L;

    foreach (var evt in events)
    {
      var eventSize = EstimateEventSize(evt);
      
      // Check if adding this event would exceed limits
      if (currentBatch.Count > 0 && 
          (currentBatch.Count >= _maxBatchSize || 
           currentSize + eventSize > _maxBatchBytes))
      {
        // Create micro-batch
        microBatches.Add(new MicroBatch
        {
          Events = new List<BufferedEvent>(currentBatch),
          PartitionPath = partitionPath,
          EstimatedSize = currentSize
        });
        
        currentBatch.Clear();
        currentSize = 0;
      }
      
      currentBatch.Add(evt);
      currentSize += eventSize;
    }

    // Add remaining events
    if (currentBatch.Any())
    {
      microBatches.Add(new MicroBatch
      {
        Events = currentBatch,
        PartitionPath = partitionPath,
        EstimatedSize = currentSize
      });
    }

    return microBatches;
  }

  /// <summary>
  /// Get partition path for an event based on timestamp and type
  /// </summary>
  private string GetPartitionPath(BufferedEvent bufferedEvent)
  {
    return _partitionStrategy.GetPartitionPath(
      bufferedEvent.Timestamp,
      bufferedEvent.Event.GetType().Name,
      bufferedEvent.StreamType);
  }

  /// <summary>
  /// Estimate the size of an event in bytes
  /// </summary>
  private long EstimateEventSize(BufferedEvent bufferedEvent)
  {
    // Basic estimation based on common field sizes
    var baseSize = 100; // Fixed overhead
    var streamIdSize = bufferedEvent.StreamId?.Length * 2 ?? 0;
    var streamTypeSize = bufferedEvent.StreamType?.Length * 2 ?? 0;
    var eventDataSize = EstimateObjectSize(bufferedEvent.Event);
    
    return baseSize + streamIdSize + streamTypeSize + eventDataSize;
  }

  private long EstimateObjectSize(object obj)
  {
    // Simple estimation - can be improved with reflection or serialization
    var json = System.Text.Json.JsonSerializer.Serialize(obj);
    return json.Length * 2; // UTF-16 encoding
  }

  /// <summary>
  /// Optimize micro-batches by merging small ones and splitting large ones
  /// </summary>
  public virtual Task<List<MicroBatch>> OptimizeBatches(
    List<MicroBatch> batches,
    CancellationToken cancellationToken = default)
  {
    var optimizedBatches = new List<MicroBatch>();
    var batchesByPath = batches.GroupBy(b => b.PartitionPath);

    foreach (var pathGroup in batchesByPath)
    {
      var pathBatches = pathGroup.OrderBy(b => b.CreatedAt).ToList();
      var mergedBatch = new List<BufferedEvent>();
      var mergedSize = 0L;

      foreach (var batch in pathBatches)
      {
        // Check if we can merge this batch
        if (mergedBatch.Count > 0 &&
            (mergedBatch.Count + batch.Events.Count > _maxBatchSize ||
             mergedSize + batch.EstimatedSize > _maxBatchBytes))
        {
          // Create optimized batch
          optimizedBatches.Add(new MicroBatch
          {
            Events = new List<BufferedEvent>(mergedBatch),
            PartitionPath = pathGroup.Key,
            EstimatedSize = mergedSize
          });
          
          mergedBatch.Clear();
          mergedSize = 0;
        }

        mergedBatch.AddRange(batch.Events);
        mergedSize += batch.EstimatedSize;
      }

      // Add remaining events
      if (mergedBatch.Any())
      {
        optimizedBatches.Add(new MicroBatch
        {
          Events = mergedBatch,
          PartitionPath = pathGroup.Key,
          EstimatedSize = mergedSize
        });
      }
    }

    _logger.LogDebug("Optimized {OriginalCount} batches into {OptimizedCount} batches",
      batches.Count, optimizedBatches.Count);

    return Task.FromResult(optimizedBatches);
  }

  /// <summary>
  /// Validate micro-batches before writing
  /// </summary>
  public virtual bool ValidateBatch(MicroBatch batch)
  {
    if (batch == null || !batch.Events.Any())
    {
      _logger.LogWarning("Invalid batch: null or empty");
      return false;
    }

    if (string.IsNullOrWhiteSpace(batch.PartitionPath))
    {
      _logger.LogWarning("Invalid batch: missing partition path");
      return false;
    }

    if (batch.Events.Count > _maxBatchSize)
    {
      _logger.LogWarning("Batch exceeds max size: {Count} > {Max}",
        batch.Events.Count, _maxBatchSize);
      return false;
    }

    if (batch.EstimatedSize > _maxBatchBytes)
    {
      _logger.LogWarning("Batch exceeds max bytes: {Size} > {Max}",
        batch.EstimatedSize, _maxBatchBytes);
      return false;
    }

    return true;
  }

  /// <summary>
  /// Get statistics about batch processing
  /// </summary>
  public virtual BatchStatistics GetStatistics(List<MicroBatch> batches)
  {
    if (!batches.Any())
    {
      return new BatchStatistics();
    }

    return new BatchStatistics
    {
      TotalBatches = batches.Count,
      TotalEvents = batches.Sum(b => b.Events.Count),
      TotalBytes = batches.Sum(b => b.EstimatedSize),
      AverageEventsPerBatch = batches.Average(b => b.Events.Count),
      AverageBytesPerBatch = batches.Average(b => b.EstimatedSize),
      MinEventsInBatch = batches.Min(b => b.Events.Count),
      MaxEventsInBatch = batches.Max(b => b.Events.Count),
      UniquePartitions = batches.Select(b => b.PartitionPath).Distinct().Count()
    };
  }
}

/// <summary>
/// Statistics about batch processing
/// </summary>
public class BatchStatistics
{
  public int TotalBatches { get; init; }
  public int TotalEvents { get; init; }
  public long TotalBytes { get; init; }
  public double AverageEventsPerBatch { get; init; }
  public double AverageBytesPerBatch { get; init; }
  public int MinEventsInBatch { get; init; }
  public int MaxEventsInBatch { get; init; }
  public int UniquePartitions { get; init; }
}