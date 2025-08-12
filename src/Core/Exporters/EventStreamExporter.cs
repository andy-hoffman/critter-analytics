using System.Diagnostics;
using System.Runtime.CompilerServices;
using JasperFx.Events;
using Marten;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Main implementation for exporting event streams to Parquet format
/// </summary>
public class EventStreamExporter : IEventStreamExporter
{
  private readonly IDocumentStore _documentStore;
  private readonly IParquetWriter _parquetWriter;
  private readonly IStorageProvider _storageProvider;
  private readonly EventQuery _eventQuery;
  private readonly EventTransformer _eventTransformer;
  private readonly EventDeduplicationService _deduplicationService;
  private readonly EventStreamExportOptions _options;
  private readonly ILogger<EventStreamExporter> _logger;

  public EventStreamExporter(
    IDocumentStore documentStore,
    IParquetWriter parquetWriter,
    IStorageProvider storageProvider,
    EventQuery? eventQuery = null,
    EventTransformer? eventTransformer = null,
    EventDeduplicationService? deduplicationService = null,
    EventStreamExportOptions? options = null,
    ILogger<EventStreamExporter>? logger = null)
  {
    _documentStore = documentStore ?? throw new ArgumentNullException(nameof(documentStore));
    _parquetWriter = parquetWriter ?? throw new ArgumentNullException(nameof(parquetWriter));
    _storageProvider = storageProvider ?? throw new ArgumentNullException(nameof(storageProvider));
    _eventQuery = eventQuery ?? new EventQuery();
    _eventTransformer = eventTransformer ?? new EventTransformer();
    _deduplicationService = deduplicationService ?? new EventDeduplicationService();
    _options = options ?? new EventStreamExportOptions();
    _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<EventStreamExporter>.Instance;
  }

  /// <summary>
  /// Export all events within a specified time range (full export)
  /// </summary>
  public async Task<ComponentExportResult> ExportFull(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
  {

    _logger.LogInformation("Starting full event stream export from {From} to {To}", from, to);

    var startTime = DateTimeOffset.UtcNow;

    try
    {
      using var session = _documentStore.QuerySession();
      
      // Get statistics for planning
      var stats = await _eventQuery.GetEventStatsAsync(session, from, to);
      _logger.LogInformation("Full export will process {EventCount} events across {TypeCount} event types", 
        stats.TotalEventCount, stats.EventTypeStats.Count);

      var totalProcessed = 0;
      var filesWritten = new List<string>();

      // Use streaming approach for large exports
      await foreach (var eventBatch in GetEventBatchesAsync(session, from, to, null))
      {
        var batchResult = await ProcessEventBatchAsync(eventBatch, ExportType.Full);
        
        totalProcessed += batchResult.ProcessedCount;
        filesWritten.AddRange(batchResult.FilesWritten);

        _logger.LogDebug("Processed batch: {ProcessedCount} events, {FileCount} files", 
          batchResult.ProcessedCount, batchResult.FilesWritten.Count);

        // Progress callback
        _options.ProgressCallback?.Invoke(new ExportProgress
        {
          ProcessedEvents = totalProcessed,
          TotalEstimatedEvents = (int)stats.TotalEventCount,
          FilesWritten = filesWritten.Count,
          CurrentBatch = eventBatch.Count
        });
      }

      var duration = DateTimeOffset.UtcNow - startTime;
      
      _logger.LogInformation("Full export completed: {RecordCount} events exported to {FileCount} files", 
        totalProcessed, filesWritten.Count);
      
      return new ComponentExportResult
      {
        Type = "EventStreams",
        Success = true,
        RecordCount = totalProcessed,
        Duration = duration,
        LastSequence = await _eventQuery.GetMaxSequenceAsync(session, to) ?? 0,
        FilePaths = filesWritten,
        FileCount = filesWritten.Count
      };
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Full export failed for period {FromTimestamp} to {ToTimestamp}", from, to);
      var duration = DateTimeOffset.UtcNow - startTime;
      return ComponentExportResult.CreateFailure("EventStreams", duration, ex.Message, ex);
    }
  }

  /// <summary>
  /// Export events since a specific sequence number (incremental export)
  /// </summary>
  public async Task<ComponentExportResult> ExportIncremental(DateTimeOffset from, DateTimeOffset to, long fromSequence, CancellationToken cancellationToken = default)
  {

    _logger.LogInformation("Starting incremental event stream export from sequence {FromSequence} between {From} and {To}", 
      fromSequence, from, to);

    var startTime = DateTimeOffset.UtcNow;

    try
    {
      using var session = _documentStore.QuerySession();

      var totalProcessed = 0;
      var filesWritten = new List<string>();
      var maxSequenceProcessed = fromSequence;

      // Use streaming approach for incremental exports
      await foreach (var eventBatch in GetEventBatchesAsync(session, from, to, fromSequence))
      {
        if (eventBatch.Count == 0)
          break;

        var batchResult = await ProcessEventBatchAsync(eventBatch, ExportType.Incremental);
        
        totalProcessed += batchResult.ProcessedCount;
        filesWritten.AddRange(batchResult.FilesWritten);

        // Track the highest sequence number processed - use single enumeration
        var batchMaxSequence = maxSequenceProcessed;
        foreach (var evt in eventBatch)
        {
          if (evt.Sequence > batchMaxSequence)
            batchMaxSequence = evt.Sequence;
        }
        maxSequenceProcessed = batchMaxSequence;

        _logger.LogDebug("Processed incremental batch: {ProcessedCount} events, max sequence: {MaxSequence}", 
          batchResult.ProcessedCount, batchMaxSequence);

        // Progress callback
        _options.ProgressCallback?.Invoke(new ExportProgress
        {
          ProcessedEvents = totalProcessed,
          FilesWritten = filesWritten.Count,
          CurrentBatch = eventBatch.Count,
          LastSequence = maxSequenceProcessed
        });
      }

      var duration = DateTimeOffset.UtcNow - startTime;
      
      _logger.LogInformation("Incremental export completed: {RecordCount} events exported to {FileCount} files, last sequence: {LastSequence}", 
        totalProcessed, filesWritten.Count, maxSequenceProcessed);
      
      return new ComponentExportResult
      {
        Type = "EventStreams",
        Success = true,
        RecordCount = totalProcessed,
        Duration = duration,
        LastSequence = maxSequenceProcessed,
        FilePaths = filesWritten,
        FileCount = filesWritten.Count
      };
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Incremental export failed for period {FromTimestamp} to {ToTimestamp}, sequence {FromSequence}", from, to, fromSequence);
      var duration = DateTimeOffset.UtcNow - startTime;
      return ComponentExportResult.CreateFailure("EventStreams", duration, ex.Message, ex);
    }
  }

  /// <summary>
  /// Get events in batches for streaming processing
  /// </summary>
  private async IAsyncEnumerable<IList<IEvent>> GetEventBatchesAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    long? fromSequence,
    [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
  {
    var processedCount = 0;
    var currentSequence = fromSequence ?? -1; // Start from -1 for full export to get all events
    var isFirstBatch = true;

    using var timeoutCts = new CancellationTokenSource(_options.QueryTimeout);
    using var combinedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

    while (!combinedCts.Token.IsCancellationRequested)
    {
      IReadOnlyList<IEvent>? events = null;
      
      try
      {
        if (fromSequence.HasValue)
        {
          // Incremental export
          events = await _eventQuery.QueryIncrementalExportAsync(session, from, to, currentSequence, _options.BatchSize, combinedCts.Token);
        }
        else
        {
          // Full export - use pagination
          if (isFirstBatch)
          {
            events = await _eventQuery.QueryFullExportAsync(session, from, to, _options.BatchSize, combinedCts.Token);
            isFirstBatch = false;
          }
          else
          {
            events = await _eventQuery.QueryFullExportAsync(session, from, to, currentSequence, _options.BatchSize, combinedCts.Token);
          }
        }
      }
      catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested)
      {
        _logger.LogWarning("Query timeout after {Timeout} while processing events", _options.QueryTimeout);
        throw new TimeoutException($"Query timeout after {_options.QueryTimeout}");
      }

      if (events == null || events.Count == 0)
        break;

      yield return events.ToList();

      // Update sequence for next batch - use single enumeration
      foreach (var evt in events)
      {
        if (evt.Sequence > currentSequence)
          currentSequence = evt.Sequence;
      }
      processedCount += events.Count;

      // Apply backpressure if needed
      if (_options.EnableBackpressure && processedCount % (_options.BatchSize * 5) == 0)
      {
        await Task.Delay(_options.BackpressureDelay, combinedCts.Token);
      }
    }
  }

  /// <summary>
  /// Process a batch of events through transformation, deduplication, partitioning, and writing
  /// </summary>
  private async Task<BatchProcessingResult> ProcessEventBatchAsync(
    IList<IEvent> events,
    ExportType exportType)
  {
    var stopwatch = Stopwatch.StartNew();
    
    // Transform events to export format
    var transformedEvents = await _eventTransformer.TransformEventsAsync(events);
    _logger.LogTrace("Transformed {EventCount} events in {ElapsedMs}ms", 
      transformedEvents.Count, stopwatch.ElapsedMilliseconds);

    // Deduplicate if enabled
    if (_options.EnableDeduplication)
    {
      transformedEvents = await _deduplicationService.DeduplicateEventsAsync(transformedEvents);
      _logger.LogTrace("Deduplicated events in {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);
    }

    // Partition events for optimal file structure
    var partitionedEvents = await _eventTransformer.TransformAndPartitionEventsAsync(events);
    _logger.LogTrace("Partitioned events into {PartitionCount} partitions in {ElapsedMs}ms", 
      partitionedEvents.Count, stopwatch.ElapsedMilliseconds);

    // Write partitions to Parquet files
    var filesWritten = new List<string>();
    var totalProcessed = 0;

    foreach (var (partitionKey, partitionEvents) in partitionedEvents)
    {
      if (partitionEvents.Count == 0)
        continue;

      try
      {
        var partitionInfo = new PartitionInfo
        {
          EventType = partitionKey.EventType,
          Timestamp = new DateTimeOffset(partitionKey.Year, partitionKey.Month, partitionKey.Day, 
                                       partitionKey.Hour, 0, 0, TimeSpan.Zero),
          FilePrefix = exportType.ToString().ToLowerInvariant()
        };

        var filePath = await _parquetWriter.WriteAsync(partitionEvents, partitionInfo);
        filesWritten.Add(filePath);
        totalProcessed += partitionEvents.Count;

        _logger.LogTrace("Wrote partition {PartitionKey} with {EventCount} events to {FilePath}", 
          partitionKey, partitionEvents.Count, filePath);
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to write partition {PartitionKey} with {EventCount} events", 
          partitionKey, partitionEvents.Count);
        
        // Continue processing other partitions
      }
    }

    stopwatch.Stop();
    _logger.LogDebug("Batch processing completed: {ProcessedCount} events, {FileCount} files in {ElapsedMs}ms", 
      totalProcessed, filesWritten.Count, stopwatch.ElapsedMilliseconds);

    return new BatchProcessingResult
    {
      ProcessedCount = totalProcessed,
      FilesWritten = filesWritten,
      ProcessingDuration = stopwatch.Elapsed
    };
  }

  /// <summary>
  /// Efficiently get the maximum sequence number from a collection
  /// </summary>
  private static long GetMaxSequence(IEnumerable<IEvent> events)
  {
    long maxSequence = 0;
    bool hasEvents = false;
    
    foreach (var evt in events)
    {
      hasEvents = true;
      if (evt.Sequence > maxSequence)
        maxSequence = evt.Sequence;
    }
    
    return hasEvents ? maxSequence : 0;
  }

  /// <summary>
  /// Export specific event types only
  /// </summary>
  public async Task<ComponentExportResult> ExportEventTypes(
    DateTimeOffset from, 
    DateTimeOffset to, 
    IEnumerable<string> eventTypes,
    long? fromSequence = null)
  {
    _logger.LogInformation("Exporting specific event types: {EventTypes}", string.Join(", ", eventTypes));

    var startTime = DateTimeOffset.UtcNow;

    try
    {
      using var session = _documentStore.QuerySession();
      
      var events = await _eventQuery.QueryEventsByTypesAsync(session, from, to, eventTypes, fromSequence, _options.BatchSize);
      var exportType = fromSequence.HasValue ? ExportType.Incremental : ExportType.Full;
      var batchResult = await ProcessEventBatchAsync(events.ToList(), exportType);

      var duration = DateTimeOffset.UtcNow - startTime;
      
      return new ComponentExportResult
      {
        Type = "EventStreams:Filtered",
        Success = true,
        RecordCount = batchResult.ProcessedCount,
        Duration = duration,
        LastSequence = GetMaxSequence(events),
        FilePaths = batchResult.FilesWritten,
        FileCount = batchResult.FilesWritten.Count
      };
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Event type export failed for types {EventTypes}, period {FromTimestamp} to {ToTimestamp}", string.Join(", ", eventTypes), from, to);
      var duration = DateTimeOffset.UtcNow - startTime;
      return ComponentExportResult.CreateFailure("EventStreams:Filtered", duration, ex.Message, ex);
    }
  }

  /// <summary>
  /// Streams events for the specified time range without loading all data into memory
  /// </summary>
  public async IAsyncEnumerable<EventRecord> StreamEventsAsync(
    DateTimeOffset from,
    DateTimeOffset to,
    [EnumeratorCancellation] CancellationToken cancellationToken = default)
  {
    _logger.LogDebug("Starting streaming export from {From} to {To}", from, to);
    
    await using var session = _documentStore.QuerySession();
    
    using var timeoutCts = new CancellationTokenSource(_options.QueryTimeout);
    using var combinedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
    
    var processedCount = 0;
    var lastTimestamp = from;
    
    while (lastTimestamp < to && !combinedCts.Token.IsCancellationRequested)
    {
      IReadOnlyList<IEvent>? events = null;
      
      try
      {
        // Query events in batches ordered by timestamp
        events = await session.Events
          .QueryAllRawEvents()
          .Where(e => e.Timestamp >= lastTimestamp && e.Timestamp < to)
          .OrderBy(e => e.Timestamp)
          .Take(_options.BatchSize)
          .ToListAsync(combinedCts.Token);
      }
      catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested)
      {
        _logger.LogWarning("Stream query timeout after {Timeout}", _options.QueryTimeout);
        yield break;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error querying events for streaming export, period {FromTimestamp} to {ToTimestamp}", from, to);
        yield break;
      }
        
      if (events == null || !events.Any())
        break;
        
      foreach (var evt in events)
      {
        cancellationToken.ThrowIfCancellationRequested();
        
        yield return new EventRecord
        {
          Id = evt.Id,
          StreamId = evt.StreamId,
          StreamKey = evt.StreamKey,
          Version = evt.Version,
          Sequence = evt.Sequence,
          EventType = evt.EventTypeName,
          Data = evt.Data,
          Metadata = evt.Headers,
          Timestamp = evt.Timestamp,
          TenantId = evt.TenantId
        };
        
        lastTimestamp = evt.Timestamp.AddTicks(1); // Move past this event for next query
        processedCount++;
      }
      
      // Apply backpressure if configured
      if (_options.EnableBackpressure && processedCount % (_options.BatchSize * 5) == 0)
      {
        try
        {
          await Task.Delay(_options.BackpressureDelay, combinedCts.Token);
        }
        catch (OperationCanceledException)
        {
          yield break;
        }
      }
    }
    
    _logger.LogDebug("Streaming export completed. Processed {Count} events", processedCount);
  }

  /// <summary>
  /// Streams events incrementally since the specified sequence number
  /// </summary>
  public async IAsyncEnumerable<EventRecord> StreamEventsIncrementalAsync(
    DateTimeOffset from,
    DateTimeOffset to, 
    long fromSequence,
    [EnumeratorCancellation] CancellationToken cancellationToken = default)
  {
    _logger.LogDebug("Starting incremental streaming export from sequence {FromSequence} between {From} and {To}", 
      fromSequence, from, to);
    
    await using var session = _documentStore.QuerySession();
    
    using var timeoutCts = new CancellationTokenSource(_options.QueryTimeout);
    using var combinedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
    
    var processedCount = 0;
    var currentSequence = fromSequence;
    
    while (!combinedCts.Token.IsCancellationRequested)
    {
      IReadOnlyList<IEvent>? events = null;
      
      try
      {
        // Query events by sequence number and time range
        events = await session.Events
          .QueryAllRawEvents()
          .Where(e => e.Sequence > currentSequence && 
                     e.Timestamp >= from && 
                     e.Timestamp < to)
          .OrderBy(e => e.Sequence)
          .Take(_options.BatchSize)
          .ToListAsync(combinedCts.Token);
      }
      catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested)
      {
        _logger.LogWarning("Incremental stream query timeout after {Timeout}", _options.QueryTimeout);
        yield break;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error querying events for incremental streaming export, period {FromTimestamp} to {ToTimestamp}, sequence {FromSequence}", from, to, fromSequence);
        yield break;
      }
        
      if (events == null || !events.Any())
        break;
        
      foreach (var evt in events)
      {
        cancellationToken.ThrowIfCancellationRequested();
        
        yield return new EventRecord
        {
          Id = evt.Id,
          StreamId = evt.StreamId,
          StreamKey = evt.StreamKey,
          Version = evt.Version,
          Sequence = evt.Sequence,
          EventType = evt.EventTypeName,
          Data = evt.Data,
          Metadata = evt.Headers,
          Timestamp = evt.Timestamp,
          TenantId = evt.TenantId
        };
        
        currentSequence = evt.Sequence;
        processedCount++;
      }
      
      // Apply backpressure if configured
      if (_options.EnableBackpressure && processedCount % (_options.BatchSize * 5) == 0)
      {
        try
        {
          await Task.Delay(_options.BackpressureDelay, combinedCts.Token);
        }
        catch (OperationCanceledException)
        {
          yield break;
        }
      }
    }
    
    _logger.LogDebug("Incremental streaming export completed. Processed {Count} events", processedCount);
  }
}

/// <summary>
/// Configuration options for event stream export operations
/// </summary>
public class EventStreamExportOptions
{
  /// <summary>
  /// Number of events to process in each batch
  /// </summary>
  public int BatchSize { get; set; } = 10_000;

  /// <summary>
  /// Timeout for individual database queries
  /// </summary>
  public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromMinutes(5);

  /// <summary>
  /// Enable event deduplication
  /// </summary>
  public bool EnableDeduplication { get; set; } = true;

  /// <summary>
  /// Enable backpressure to prevent overwhelming the system
  /// </summary>
  public bool EnableBackpressure { get; set; } = true;

  /// <summary>
  /// Delay to apply when backpressure is triggered
  /// </summary>
  public TimeSpan BackpressureDelay { get; set; } = TimeSpan.FromMilliseconds(100);

  /// <summary>
  /// Callback for export progress updates
  /// </summary>
  public Action<ExportProgress>? ProgressCallback { get; set; }

  /// <summary>
  /// Maximum number of concurrent partition writes
  /// </summary>
  public int MaxConcurrentWrites { get; set; } = 3;

  /// <summary>
  /// Whether to validate data integrity during export
  /// </summary>
  public bool ValidateDataIntegrity { get; set; } = false;
}

/// <summary>
/// Progress information for export operations
/// </summary>
public class ExportProgress
{
  public int ProcessedEvents { get; set; }
  public int? TotalEstimatedEvents { get; set; }
  public int FilesWritten { get; set; }
  public int CurrentBatch { get; set; }
  public long? LastSequence { get; set; }
  
  public double? ProgressPercentage => 
    TotalEstimatedEvents.HasValue && TotalEstimatedEvents > 0 
      ? (double)ProcessedEvents / TotalEstimatedEvents.Value * 100 
      : null;
}

/// <summary>
/// Result of processing a single batch of events
/// </summary>
public class BatchProcessingResult
{
  public int ProcessedCount { get; set; }
  public List<string> FilesWritten { get; set; } = new();
  public TimeSpan ProcessingDuration { get; set; }
}