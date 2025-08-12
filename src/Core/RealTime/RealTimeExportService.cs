using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.RealTime;

/// <summary>
/// Background service for real-time event export with micro-batching
/// </summary>
public class RealTimeExportService : BackgroundService
{
  private readonly IEventBuffer _eventBuffer;
  private readonly IStorageProvider _storageProvider;
  private readonly IParquetWriter _parquetWriter;
  private readonly MicroBatchProcessor _batchProcessor;
  private readonly BackpressureManager _backpressureManager;
  private readonly AdaptiveBatching _adaptiveBatching;
  private readonly RealTimeExportOptions _options;
  private readonly ILogger<RealTimeExportService> _logger;
  private readonly SemaphoreSlim _writeSemaphore;
  private readonly Channel<MicroBatch> _writeChannel;
  
  // Memory management using pooling
  private readonly ArrayPool<byte> _bufferPool = ArrayPool<byte>.Shared;
  private readonly MemoryPool<byte> _memoryPool = MemoryPool<byte>.Shared;
  
  // Metrics
  private long _totalEventsProcessed;
  private long _totalBatchesWritten;
  private long _totalBytesWritten;
  private DateTime _lastFlushTime = DateTime.UtcNow;

  public RealTimeExportService(
    IEventBuffer eventBuffer,
    IStorageProvider storageProvider,
    IParquetWriter parquetWriter,
    MicroBatchProcessor batchProcessor,
    BackpressureManager backpressureManager,
    AdaptiveBatching adaptiveBatching,
    IOptions<AnalyticsOptions> options,
    ILogger<RealTimeExportService> logger)
  {
    _eventBuffer = eventBuffer;
    _storageProvider = storageProvider;
    _parquetWriter = parquetWriter;
    _batchProcessor = batchProcessor;
    _backpressureManager = backpressureManager;
    _adaptiveBatching = adaptiveBatching;
    _options = options.Value.RealTimeExport;
    _logger = logger;
    
    // Initialize write semaphore for concurrent write limiting
    _writeSemaphore = new SemaphoreSlim(
      _options.MaxConcurrentWrites,
      _options.MaxConcurrentWrites);
    
    // Create write channel for decoupling batch creation from writing
    _writeChannel = Channel.CreateUnbounded<MicroBatch>(new UnboundedChannelOptions
    {
      SingleReader = false,
      SingleWriter = false
    });
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    _logger.LogInformation("Starting real-time export service with batch size {BatchSize}, flush interval {FlushInterval}",
      _options.BatchSize, _options.FlushInterval);

    // Start the write consumer task
    var writeTask = ConsumeWriteQueue(stoppingToken);
    
    // Start the batch aggregation task
    var batchTask = ProcessBatches(stoppingToken);
    
    // Start the metrics reporting task
    var metricsTask = ReportMetrics(stoppingToken);
    
    try
    {
      await Task.WhenAll(writeTask, batchTask, metricsTask);
    }
    catch (OperationCanceledException)
    {
      _logger.LogInformation("Real-time export service is shutting down");
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Fatal error in real-time export service");
      throw;
    }
  }

  private async Task ProcessBatches(CancellationToken cancellationToken)
  {
    var flushTimer = new PeriodicTimer(_options.FlushInterval);
    var currentBatch = new List<BufferedEvent>();
    var batchStartTime = DateTime.UtcNow;
    
    while (!cancellationToken.IsCancellationRequested)
    {
      try
      {
        // Check backpressure
        var backpressureStatus = await _backpressureManager.GetStatusAsync();
        if (backpressureStatus.ShouldThrottle)
        {
          _logger.LogWarning("Backpressure active: {Reason}, throttling for {Delay}",
            backpressureStatus.Reason, backpressureStatus.ThrottleDelay);
          await Task.Delay(backpressureStatus.ThrottleDelay, cancellationToken);
          continue;
        }

        // Try to read from buffer with timeout
        var readTimeout = TimeSpan.FromMilliseconds(100);
        var events = await _eventBuffer.TakeBatchAsync(
          _adaptiveBatching.GetOptimalBatchSize(),
          readTimeout,
          cancellationToken);

        if (events.Any())
        {
          currentBatch.AddRange(events);
          _adaptiveBatching.RecordBatchRead(events.Count);
        }

        // Check if we should flush
        var shouldFlush = await ShouldFlush(currentBatch, batchStartTime, flushTimer, cancellationToken);
        
        if (shouldFlush && currentBatch.Any())
        {
          await FlushBatch(currentBatch, cancellationToken);
          currentBatch.Clear();
          batchStartTime = DateTime.UtcNow;
          _lastFlushTime = DateTime.UtcNow;
        }
      }
      catch (OperationCanceledException)
      {
        // Graceful shutdown - flush remaining events
        if (currentBatch.Any())
        {
          _logger.LogInformation("Flushing {Count} events during shutdown", currentBatch.Count);
          await FlushBatch(currentBatch, CancellationToken.None);
        }
        throw;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error processing batch, will retry");
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
      }
    }
  }

  private async Task<bool> ShouldFlush(
    List<BufferedEvent> batch,
    DateTime batchStartTime,
    PeriodicTimer flushTimer,
    CancellationToken cancellationToken)
  {
    // Size-based flush
    if (batch.Count >= _options.BatchSize)
    {
      _logger.LogDebug("Flushing batch due to size: {Count} >= {MaxSize}",
        batch.Count, _options.BatchSize);
      return true;
    }

    // Memory-based flush
    var estimatedSize = EstimateBatchSize(batch);
    if (estimatedSize >= _options.OptimalFileSize)
    {
      _logger.LogDebug("Flushing batch due to memory size: {Size} >= {OptimalSize}",
        estimatedSize, _options.OptimalFileSize);
      return true;
    }

    // Time-based flush
    var batchAge = DateTime.UtcNow - batchStartTime;
    if (batchAge >= _options.MaxBatchAge)
    {
      _logger.LogDebug("Flushing batch due to age: {Age} >= {MaxAge}",
        batchAge, _options.MaxBatchAge);
      return true;
    }

    // Periodic flush - add timeout to prevent hanging
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(100));
    
    try
    {
      if (await flushTimer.WaitForNextTickAsync(timeoutCts.Token))
      {
        if (batch.Any())
        {
          _logger.LogDebug("Flushing batch due to periodic timer");
          return true;
        }
      }
    }
    catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
    {
      // Timer timeout - just continue without flushing
    }

    return false;
  }

  private async Task FlushBatch(List<BufferedEvent> events, CancellationToken cancellationToken)
  {
    using var activity = new Activity("FlushBatch").Start();
    activity.SetTag("batch.size", events.Count);

    try
    {
      // Process batch into micro-batches
      var microBatches = await _batchProcessor.ProcessBatch(events, cancellationToken);
      
      foreach (var microBatch in microBatches)
      {
        // Queue for writing
        await _writeChannel.Writer.WriteAsync(microBatch, cancellationToken);
      }

      _totalEventsProcessed += events.Count;
      _adaptiveBatching.RecordFlush(events.Count, DateTime.UtcNow - _lastFlushTime);
      
      _logger.LogDebug("Queued {BatchCount} micro-batches from {EventCount} events",
        microBatches.Count, events.Count);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to flush batch of {Count} events", events.Count);
      _backpressureManager.RecordWriteFailure();
      throw;
    }
  }

  private async Task ConsumeWriteQueue(CancellationToken cancellationToken)
  {
    await foreach (var microBatch in _writeChannel.Reader.ReadAllAsync(cancellationToken))
    {
      // Acquire write semaphore
      if (!await _writeSemaphore.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken))
      {
        _logger.LogWarning("Write pipeline saturated, applying backpressure");
        _backpressureManager.RecordWriteBackpressure();
        continue;
      }

      try
      {
        await WriteMicroBatch(microBatch, cancellationToken);
        _backpressureManager.RecordWriteSuccess();
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to write micro-batch");
        _backpressureManager.RecordWriteFailure();
        
        // Requeue for retry if not cancelled
        if (!cancellationToken.IsCancellationRequested)
        {
          microBatch.RetryCount++;
          if (microBatch.RetryCount < 3) // Max 3 retries
          {
            await _writeChannel.Writer.WriteAsync(microBatch, cancellationToken);
          }
          else
          {
            _logger.LogError("Dropping micro-batch after {MaxRetries} failed attempts", 3);
          }
        }
      }
      finally
      {
        _writeSemaphore.Release();
      }
    }
  }

  private async Task WriteMicroBatch(MicroBatch microBatch, CancellationToken cancellationToken)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      // Write to Parquet
      var writtenFiles = await _parquetWriter.WriteBatchAsync(
        microBatch.Events,
        microBatch.PartitionPath,
        cancellationToken);

      _totalBatchesWritten++;
      _totalBytesWritten += microBatch.EstimatedSize;
      
      _logger.LogDebug("Wrote micro-batch to {Path}: {EventCount} events, {FileCount} files in {Duration}ms",
        microBatch.PartitionPath,
        microBatch.Events.Count,
        writtenFiles?.Count ?? -1,
        stopwatch.ElapsedMilliseconds);

      // Record metrics for adaptive batching
      _adaptiveBatching.RecordWritePerformance(
        microBatch.Events.Count,
        stopwatch.Elapsed,
        microBatch.EstimatedSize);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to write micro-batch to {Path}", microBatch.PartitionPath);
      throw;
    }
  }

  private async Task ReportMetrics(CancellationToken cancellationToken)
  {
    var reportInterval = TimeSpan.FromMinutes(1);
    var timer = new PeriodicTimer(reportInterval);
    
    while (!cancellationToken.IsCancellationRequested)
    {
      try
      {
        // Add timeout to prevent hanging in tests
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(100));

        try
        {
          if (await timer.WaitForNextTickAsync(timeoutCts.Token))
          {
            var memoryUsage = GC.GetTotalMemory(false) / (1024 * 1024); // MB
            var throughput = _adaptiveBatching.GetCurrentThroughput();

            _logger.LogInformation(
              "Real-time export metrics - Events: {TotalEvents}, Batches: {TotalBatches}, " +
              "Bytes: {TotalBytes:N0}, Memory: {Memory}MB, Throughput: {Throughput:F2} events/sec",
              _totalEventsProcessed,
              _totalBatchesWritten,
              _totalBytesWritten,
              memoryUsage,
              throughput);

            // Check memory usage and apply backpressure - let runtime handle memory management
            if (memoryUsage > _options.MaxMemoryUsageMB)
            {
              _logger.LogWarning("Memory usage {Current}MB exceeds limit {Max}MB, applying memory backpressure",
                memoryUsage, _options.MaxMemoryUsageMB);
              
              // Use backpressure mechanism to slow down processing naturally
              _backpressureManager.RecordWriteBackpressure();
              
              // Reduce batch sizes to lower memory pressure
              _adaptiveBatching.ReduceBatchSize();
              
              // If memory pressure is extreme (>150% of limit), apply stricter throttling
              if (memoryUsage > _options.MaxMemoryUsageMB * 1.5)
              {
                _logger.LogWarning("Extreme memory pressure detected at {Current}MB, applying strict throttling",
                  memoryUsage);
                
                // Apply more aggressive backpressure without forcing GC
                _backpressureManager.ApplyStrictThrottling();
              }
            }
            else if (memoryUsage < _options.MaxMemoryUsageMB * 0.7)
            {
              // Memory usage is healthy, allow batch sizes to increase
              _adaptiveBatching.IncreaseBatchSize();
            }
          }
        }
        catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
          // Timer timeout - continue without reporting
          continue;
        }
      }
      catch (OperationCanceledException)
      {
        break;
      }
    }
  }

  private long EstimateBatchSize(List<BufferedEvent> events)
  {
    // Rough estimation: 500 bytes per event on average
    return events.Count * 500;
  }
  
  /// <summary>
  /// Gets a pooled buffer for temporary data storage
  /// </summary>
  public IMemoryOwner<byte> GetPooledMemory(int minSize)
  {
    return _memoryPool.Rent(minSize);
  }
  
  /// <summary>
  /// Gets a pooled byte array for reusable buffer operations
  /// </summary>
  public byte[] RentBuffer(int minSize)
  {
    return _bufferPool.Rent(minSize);
  }
  
  /// <summary>
  /// Returns a rented buffer to the pool
  /// </summary>
  public void ReturnBuffer(byte[] buffer, bool clearBuffer = false)
  {
    if (buffer != null)
    {
      _bufferPool.Return(buffer, clearBuffer);
    }
  }

  public override async Task StopAsync(CancellationToken cancellationToken)
  {
    _logger.LogInformation("Stopping real-time export service gracefully");
    
    try
    {
      // First stop the base service to cancel ExecuteAsync
      await base.StopAsync(cancellationToken);
      
      // Signal completion to write channel
      _writeChannel.Writer.TryComplete();
      
      _logger.LogInformation(
        "Real-time export service stopped. Total events processed: {Events}, Total batches: {Batches}",
        _totalEventsProcessed, _totalBatchesWritten);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Error during graceful shutdown");
    }
  }

  public override void Dispose()
  {
    _writeSemaphore?.Dispose();
    _writeChannel?.Writer?.TryComplete();
    _memoryPool?.Dispose();
    base.Dispose();
  }
}

/// <summary>
/// Represents a micro-batch of events ready for writing
/// </summary>
public class MicroBatch
{
  public required List<BufferedEvent> Events { get; init; }
  public required string PartitionPath { get; init; }
  public required long EstimatedSize { get; init; }
  public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
  public int RetryCount { get; set; }
}