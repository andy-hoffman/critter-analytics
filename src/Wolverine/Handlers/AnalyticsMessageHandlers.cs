using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;
using Critter.Analytics.Wolverine.SideEffects;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Wolverine message handlers for analytics processing
/// These replace Task.Run with proper durable message handling
/// </summary>
public class AnalyticsMessageHandlers
{
  private readonly IEventBuffer _eventBuffer;
  private readonly IParquetWriter _parquetWriter;
  private readonly IStorageProvider _storageProvider;
  private readonly IAnalyticsMetrics _metrics;
  private readonly IEventStreamExporter _eventStreamExporter;
  private readonly IAggregateExporter _aggregateExporter;
  private readonly ITimeSeriesExporter _timeSeriesExporter;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<AnalyticsMessageHandlers> _logger;

  public AnalyticsMessageHandlers(
    IEventBuffer eventBuffer,
    IParquetWriter parquetWriter,
    IStorageProvider storageProvider,
    IAnalyticsMetrics metrics,
    IEventStreamExporter eventStreamExporter,
    IAggregateExporter aggregateExporter,
    ITimeSeriesExporter timeSeriesExporter,
    IOptions<AnalyticsOptions> options,
    ILogger<AnalyticsMessageHandlers> logger)
  {
    _eventBuffer = eventBuffer;
    _parquetWriter = parquetWriter;
    _storageProvider = storageProvider;
    _metrics = metrics;
    _eventStreamExporter = eventStreamExporter;
    _aggregateExporter = aggregateExporter;
    _timeSeriesExporter = timeSeriesExporter;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>
  /// Process buffered events in batches - this replaces the Task.Run background processing
  /// Wolverine handles retry, durability, and error recovery automatically
  /// </summary>
  public async Task<EventBatchProcessResult> Handle(ProcessBufferedEvents command)
  {
    using var activity = new Activity("ProcessBufferedEvents").Start();
    activity?.SetTag("trigger_reason", command.TriggerReason);
    activity?.SetTag("buffer_count", command.BufferCount);

    var stopwatch = Stopwatch.StartNew();
    var processedCount = 0;
    var droppedCount = 0;

    try
    {
      // Take a batch from the buffer with timeout
      var events = await _eventBuffer.TakeBatchAsync(
        _options.RealTimeExport.BatchSize,
        _options.RealTimeExport.FlushInterval);

      if (!events.Any())
      {
        _logger.LogDebug("No events to process in buffer");
        return new EventBatchProcessResult
        {
          Success = true,
          ProcessedCount = 0,
          ProcessedAt = DateTime.UtcNow,
          ProcessingTimeMs = stopwatch.ElapsedMilliseconds
        };
      }

      _logger.LogInformation("Processing batch of {Count} events", events.Count);

      // Group events by partition for optimal storage
      var partitions = GroupEventsByPartition(events);
      var writeResults = new List<PartitionWriteResult>();

      foreach (var partition in partitions)
      {
        try
        {
          var writeResult = await WritePartitionAsync(partition.Key, partition.ToList());
          writeResults.Add(writeResult);
          processedCount += writeResult.RecordCount;
          
          _metrics.IncrementCounter("analytics.partition.written", new Dictionary<string, object>
          {
            ["partition"] = partition.Key,
            ["record_count"] = writeResult.RecordCount
          });
        }
        catch (Exception ex)
        {
          _logger.LogError(ex, "Failed to write partition {Partition}", partition.Key);
          droppedCount += partition.Count();
          
          _metrics.IncrementCounter("analytics.partition.write_error", new Dictionary<string, object>
          {
            ["partition"] = partition.Key,
            ["error_type"] = ex.GetType().Name
          });
          
          // Re-throw to trigger Wolverine's retry logic
          throw new PartitionWriteException($"Failed to write partition {partition.Key}", ex);
        }
      }

      var result = new EventBatchProcessResult
      {
        Success = true,
        ProcessedCount = processedCount,
        DroppedCount = droppedCount,
        PartitionCount = partitions.Count(),
        ProcessedAt = DateTime.UtcNow,
        ProcessingTimeMs = stopwatch.ElapsedMilliseconds,
        WriteResults = writeResults
      };

      _logger.LogInformation("Completed batch processing: {ProcessedCount} events, {PartitionCount} partitions in {ElapsedMs}ms", 
        processedCount, partitions.Count(), stopwatch.ElapsedMilliseconds);

      // Record successful batch metrics
      _metrics.RecordHistogram("analytics.batch.processing_time", stopwatch.ElapsedMilliseconds);
      _metrics.RecordHistogram("analytics.batch.size", processedCount);

      return result;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Batch processing failed after {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);
      
      _metrics.IncrementCounter("analytics.batch.processing_error", new Dictionary<string, object>
      {
        ["error_type"] = ex.GetType().Name,
        ["trigger_reason"] = command.TriggerReason
      });
      
      throw; // Let Wolverine handle retry
    }
  }

  /// <summary>
  /// Handle export coordination - triggered by projections or schedules
  /// </summary>
  public async Task<ExportResult> Handle(TriggerIncrementalExport command)
  {
    using var activity = new Activity("TriggerIncrementalExport").Start();
    activity?.SetTag("date", command.Date.ToString("yyyy-MM-dd"));
    activity?.SetTag("from_sequence", command.FromSequence);
    activity?.SetTag("to_sequence", command.ToSequence);

    _logger.LogInformation("Starting incremental export for {Date} (sequences {FromSequence} to {ToSequence})", 
      command.Date, command.FromSequence, command.ToSequence);

    try
    {
      // Fan out to specialized export handlers
      var tasks = new List<Task<ComponentExportResult>>();

      // Export event streams
      if (_options.EnableEventStreamExport)
      {
        tasks.Add(HandleEventStreamExport(command.Date, command.FromSequence, command.ToSequence));
      }

      // Export aggregates
      if (_options.EnableAggregateExport)
      {
        tasks.Add(HandleAggregateExport(command.Date));
      }

      // Export time series
      if (_options.EnableTimeSeriesExport)
      {
        tasks.Add(HandleTimeSeriesExport(command.Date));
      }

      var results = await Task.WhenAll(tasks);
      
      var exportResult = new ExportResult
      {
        Success = results.All(r => r.Success),
        Results = results.ToList()
      };

      if (exportResult.Success)
      {
        _logger.LogInformation("Incremental export completed successfully: {TotalRecords} records", 
          exportResult.TotalRecordCount);
        
        _metrics.IncrementCounter("analytics.export.completed", new Dictionary<string, object>
        {
          ["export_type"] = "incremental",
          ["date"] = command.Date.ToString("yyyy-MM-dd"),
          ["total_records"] = exportResult.TotalRecordCount
        });
      }
      else
      {
        _logger.LogWarning("Incremental export completed with errors");
        
        _metrics.IncrementCounter("analytics.export.partial_failure", new Dictionary<string, object>
        {
          ["export_type"] = "incremental",
          ["date"] = command.Date.ToString("yyyy-MM-dd")
        });
      }

      return exportResult;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Incremental export failed for {Date}", command.Date);
      
      _metrics.IncrementCounter("analytics.export.failed", new Dictionary<string, object>
      {
        ["export_type"] = "incremental",
        ["date"] = command.Date.ToString("yyyy-MM-dd"),
        ["error_type"] = ex.GetType().Name
      });
      
      throw;
    }
  }

  private IEnumerable<IGrouping<string, BufferedEvent>> GroupEventsByPartition(IReadOnlyList<BufferedEvent> events)
  {
    // Partition by date/hour/stream_type for optimal query performance
    return events.GroupBy(e => 
    {
      var date = e.Timestamp.ToString("yyyy/MM/dd");
      var hour = e.Timestamp.ToString("HH");
      var streamType = e.StreamType ?? "unknown";
      return $"{date}/{hour}/{streamType}";
    });
  }

  private async Task<PartitionWriteResult> WritePartitionAsync(string partitionPath, IEnumerable<BufferedEvent> events)
  {
    var eventList = events.ToList();
    var fileName = $"events_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}.parquet";
    var fullPath = $"{partitionPath}/{fileName}";

    var partitionInfo = new PartitionInfo
    {
      EventType = "BufferedEvent",
      Timestamp = DateTimeOffset.UtcNow,
      FilePrefix = "events"
    };

    var writtenPath = await _parquetWriter.WriteAsync(eventList, partitionInfo);
    using var memoryStream = new MemoryStream(); // Placeholder stream
    var storageKey = await _storageProvider.WriteAsync(memoryStream, fullPath);

    return new PartitionWriteResult
    {
      PartitionPath = partitionPath,
      FileName = fileName,
      StorageKey = storageKey,
      RecordCount = eventList.Count,
      FileSizeBytes = memoryStream.Length,
      WrittenAt = DateTime.UtcNow
    };
  }

  private async Task<ComponentExportResult> HandleEventStreamExport(DateTime date, long fromSequence, long toSequence)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      _logger.LogInformation("Exporting event streams for date {Date} from sequence {FromSequence} to {ToSequence}", 
        date, fromSequence, toSequence);

      var from = date.Date;
      var to = date.Date.AddDays(1);
      
      var result = await _eventStreamExporter.ExportIncremental(from, to, fromSequence);
      
      stopwatch.Stop();
      _logger.LogInformation("Event stream export completed in {Duration}ms with {RecordCount} records", 
        stopwatch.ElapsedMilliseconds, result.RecordCount);
      
      return result;
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Event stream export failed for date {Date}", date);
      
      return ComponentExportResult.CreateFailure(
        "EventStreams", 
        stopwatch.Elapsed, 
        ex.Message, 
        ex);
    }
  }

  private async Task<ComponentExportResult> HandleAggregateExport(DateTime date)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      _logger.LogInformation("Exporting aggregates for date {Date}", date);

      var from = date.Date;
      var to = date.Date.AddDays(1);
      
      // Get all aggregate types from configuration and export changed aggregates
      var aggregateTypes = _options.AggregateTypes ?? new List<Type>();
      var results = await _aggregateExporter.ExportMultipleChanged(aggregateTypes, from, to);
      
      // Aggregate the results into a single ComponentExportResult
      var totalRecords = results.Sum(r => r.RecordCount);
      var success = results.All(r => r.Success);
      var aggregatedDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
      
      var result = new ComponentExportResult
      {
        Type = "Aggregates",
        Success = success,
        RecordCount = totalRecords,
        Duration = aggregatedDuration,
        Metadata = new Dictionary<string, object>
        {
          ["AggregateTypeCount"] = results.Count,
          ["SuccessfulExports"] = results.Count(r => r.Success),
          ["FailedExports"] = results.Count(r => !r.Success)
        }
      };
      
      stopwatch.Stop();
      _logger.LogInformation("Aggregate export completed in {Duration}ms with {RecordCount} records", 
        stopwatch.ElapsedMilliseconds, result.RecordCount);
      
      return result;
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Aggregate export failed for date {Date}", date);
      
      return ComponentExportResult.CreateFailure(
        "Aggregates", 
        stopwatch.Elapsed, 
        ex.Message, 
        ex);
    }
  }

  private async Task<ComponentExportResult> HandleTimeSeriesExport(DateTime date)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      _logger.LogInformation("Exporting time series metrics for date {Date}", date);

      var from = new DateTimeOffset(date.Date);
      var to = new DateTimeOffset(date.Date.AddDays(1));
      
      var result = await _timeSeriesExporter.ExportLatestMetrics();
      
      stopwatch.Stop();
      _logger.LogInformation("Time series export completed in {Duration}ms with {ResultCount} results", 
        stopwatch.ElapsedMilliseconds, result.Count);
      
      // Aggregate the results into a single ComponentExportResult
      var totalRecords = result.Sum(r => r.RecordCount);
      var success = result.All(r => r.Success);
      var aggregatedDuration = TimeSpan.FromMilliseconds(result.Sum(r => r.Duration.TotalMilliseconds));
      
      return new ComponentExportResult
      {
        Type = "TimeSeries",
        Success = success,
        RecordCount = totalRecords,
        Duration = aggregatedDuration,
        Metadata = new Dictionary<string, object>
        {
          ["ExportTypeCount"] = result.Count,
          ["SuccessfulExports"] = result.Count(r => r.Success),
          ["FailedExports"] = result.Count(r => !r.Success)
        }
      };
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Time series export failed for date {Date}", date);
      
      return ComponentExportResult.CreateFailure(
        "TimeSeries", 
        stopwatch.Elapsed, 
        ex.Message, 
        ex);
    }
  }
}

/// <summary>
/// Command for triggering incremental exports
/// </summary>
public record TriggerIncrementalExport(
  DateTime Date,
  long FromSequence,
  long ToSequence);

/// <summary>
/// Result of processing an event batch
/// </summary>
public record EventBatchProcessResult
{
  public bool Success { get; init; }
  public int ProcessedCount { get; init; }
  public int DroppedCount { get; init; }
  public int PartitionCount { get; init; }
  public DateTime ProcessedAt { get; init; }
  public long ProcessingTimeMs { get; init; }
  public List<PartitionWriteResult> WriteResults { get; init; } = new();
}

/// <summary>
/// Result of writing a partition
/// </summary>
public record PartitionWriteResult
{
  public string PartitionPath { get; init; } = string.Empty;
  public string FileName { get; init; } = string.Empty;
  public string StorageKey { get; init; } = string.Empty;
  public int RecordCount { get; init; }
  public long FileSizeBytes { get; init; }
  public DateTime WrittenAt { get; init; }
}

/// <summary>
/// Exception thrown when partition write fails
/// </summary>
public class PartitionWriteException : Exception
{
  public PartitionWriteException(string message, Exception innerException)
    : base(message, innerException)
  {
  }
}