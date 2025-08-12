using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Buffering
{
  /// <summary>
  /// High-performance event buffer implementation using System.Threading.Channels
  /// Optimized for Wolverine/Marten analytics workloads with proper backpressure handling
  /// </summary>
  public class ChannelEventBuffer : IEventBuffer, IDisposable
  {
    private readonly Channel<BufferedEvent> _channel;
    private readonly ChannelWriter<BufferedEvent> _writer;
    private readonly ChannelReader<BufferedEvent> _reader;
    private readonly ILogger<ChannelEventBuffer> _logger;
    private readonly IAnalyticsMetrics? _analyticsMetrics;
    private readonly BufferMetrics _metrics;
    private readonly RealTimeExportOptions _options;
    private readonly int _capacity;
    private readonly BufferFullStrategy _fullStrategy;
    private readonly object _disposeLock = new();
    private volatile bool _disposed;
    private DateTime _lastFlushTrigger = DateTime.UtcNow;
    
    public ChannelEventBuffer(
      IOptions<AnalyticsOptions> analyticsOptions,
      ILogger<ChannelEventBuffer> logger,
      IAnalyticsMetrics? analyticsMetrics = null)
    {
      _options = analyticsOptions?.Value?.RealTimeExport ?? throw new ArgumentNullException(nameof(analyticsOptions));
      _capacity = _options.BufferSize;
      _fullStrategy = _options.BufferFullStrategy;
      _logger = logger ?? throw new ArgumentNullException(nameof(logger));
      _analyticsMetrics = analyticsMetrics;
      _metrics = new BufferMetrics();
      
      if (_capacity <= 0)
        throw new ArgumentException("Buffer capacity must be greater than zero", nameof(_capacity));
      
      // Configure channel based on strategy
      var channelOptions = new BoundedChannelOptions(_capacity)
      {
        FullMode = _fullStrategy == BufferFullStrategy.Wait 
          ? BoundedChannelFullMode.Wait  // Block when full
          : BoundedChannelFullMode.DropWrite, // Drop when full
        SingleReader = false, // Multiple export workers can read
        SingleWriter = false, // Multiple event sources can write
        AllowSynchronousContinuations = false // Don't block I/O threads
      };
      
      _channel = Channel.CreateBounded<BufferedEvent>(channelOptions);
      _writer = _channel.Writer;
      _reader = _channel.Reader;
      
      _logger.LogInformation("ChannelEventBuffer initialized with capacity {Capacity} and strategy {Strategy}", _capacity, _fullStrategy);
    }

    // Legacy constructor for backward compatibility
    public ChannelEventBuffer(
      int capacity,
      BufferFullStrategy fullStrategy,
      ILogger<ChannelEventBuffer> logger) : this(
        Options.Create(new AnalyticsOptions 
        { 
          RealTimeExport = new RealTimeExportOptions 
          { 
            BufferSize = capacity,
            BufferFullStrategy = fullStrategy
          }
        }),
        logger)
    {
      _fullStrategy = fullStrategy;
    }
    
    public int Count => _reader.CanCount ? _reader.Count : -1;
    
    public int Capacity => _capacity;
    
    public IBufferMetrics Metrics => _metrics;

    /// <summary>
    /// Gets the buffer utilization percentage (0-100)
    /// </summary>
    public double UtilizationPercent => Count >= 0 ? (double)Count / _capacity * 100.0 : 0.0;

    /// <summary>
    /// Checks if the buffer should trigger a flush based on configuration
    /// Used by Wolverine side effects to determine when to trigger batch processing
    /// </summary>
    public bool ShouldTriggerFlush()
    {
      var timeSinceLastFlush = DateTime.UtcNow - _lastFlushTrigger;
      var countThresholdReached = Count >= _options.BatchSize;
      var timeThresholdReached = timeSinceLastFlush >= _options.FlushInterval;
      
      return countThresholdReached || timeThresholdReached;
    }

    /// <summary>
    /// Marks that a flush was triggered (updates last flush time)
    /// </summary>
    public void MarkFlushTriggered()
    {
      _lastFlushTrigger = DateTime.UtcNow;
    }
    
    public bool TryAdd(BufferedEvent @event)
    {
      ThrowIfDisposed();
      
      if (@event == null)
        throw new ArgumentNullException(nameof(@event));
      
      var stopwatch = Stopwatch.StartNew();
      
      try
      {
        bool added = _writer.TryWrite(@event);
        
        if (added)
        {
          _metrics.IncrementAdded();
          
          // Report to analytics metrics if available
          _analyticsMetrics?.IncrementCounter("analytics.buffer.added", new Dictionary<string, object>
          {
            ["event_type"] = @event.EventType ?? "unknown",
            ["stream_type"] = @event.StreamType ?? "unknown"
          });
          
          return true;
        }
        else
        {
          // TryWrite returns false when channel is full or closed
          _logger.LogDebug("Event dropped due to buffer full - buffer at capacity {Capacity}", _capacity);
          _metrics.IncrementDropped();
          
          // Report to analytics metrics if available  
          _analyticsMetrics?.IncrementCounter("analytics.buffer.dropped", new Dictionary<string, object>
          {
            ["event_type"] = @event.EventType ?? "unknown",
            ["stream_type"] = @event.StreamType ?? "unknown",
            ["reason"] = "buffer_full"
          });
          
          return false;
        }
      }
      finally
      {
        _metrics.AddWaitTime(stopwatch.ElapsedMilliseconds);
      }
    }
    
    public async Task<bool> TryAddAsync(BufferedEvent @event, CancellationToken cancellationToken = default)
    {
      ThrowIfDisposed();
      
      if (@event == null)
        throw new ArgumentNullException(nameof(@event));
      
      var stopwatch = Stopwatch.StartNew();
      
      try
      {
        bool added;
        
        if (_fullStrategy == BufferFullStrategy.Wait)
        {
          // Wait for space to become available
          await _writer.WriteAsync(@event, cancellationToken);
          added = true;
        }
        else
        {
          // Drop if full
          added = _writer.TryWrite(@event);
        }
        
        if (added)
        {
          _metrics.IncrementAdded();
          
          // Report to analytics metrics if available
          _analyticsMetrics?.IncrementCounter("analytics.buffer.added", new Dictionary<string, object>
          {
            ["event_type"] = @event.EventType ?? "unknown",
            ["stream_type"] = @event.StreamType ?? "unknown"
          });
        }
        else
        {
          _metrics.IncrementDropped();
          _logger.LogDebug("Event dropped due to buffer full - buffer at capacity {Capacity}", _capacity);
          
          // Report to analytics metrics if available
          _analyticsMetrics?.IncrementCounter("analytics.buffer.dropped", new Dictionary<string, object>
          {
            ["event_type"] = @event.EventType ?? "unknown",
            ["stream_type"] = @event.StreamType ?? "unknown",
            ["reason"] = "buffer_full"
          });
        }
        
        return added;
      }
      catch (ChannelClosedException)
      {
        _logger.LogWarning("Cannot add event - channel is closed");
        _metrics.IncrementDropped();
        return false;
      }
      catch (OperationCanceledException)
      {
        // Don't increment dropped counter for cancellation - the operation was cancelled, not dropped
        throw;
      }
      finally
      {
        _metrics.AddWaitTime(stopwatch.ElapsedMilliseconds);
      }
    }
    
    /// <summary>
    /// Takes a batch of events from the buffer with optimized performance for Wolverine processing
    /// </summary>
    public async Task<IReadOnlyList<BufferedEvent>> TakeBatchAsync(
      int maxSize,
      TimeSpan timeout,
      CancellationToken cancellationToken = default)
    {
      ThrowIfDisposed();
      
      if (maxSize <= 0)
        throw new ArgumentException("Max size must be greater than zero", nameof(maxSize));
      
      // Use optimal batch size based on configuration
      var optimalBatchSize = Math.Min(maxSize, _options.BatchSize);
      var batch = new List<BufferedEvent>(optimalBatchSize);
      var stopwatch = Stopwatch.StartNew();
      
      using var timeoutCts = new CancellationTokenSource(timeout);
      using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
        cancellationToken, timeoutCts.Token);
      
      try
      {
        // First try to read immediately available events (non-blocking)
        while (batch.Count < optimalBatchSize && _reader.TryRead(out var immediateItem))
        {
          batch.Add(immediateItem);
        }
        
        // If we got a decent batch, return immediately for low latency
        if (batch.Count >= Math.Min(optimalBatchSize / 4, 100))
        {
          _metrics.IncrementTaken(batch.Count);
          _metrics.IncrementBatchesTaken();
          _logger.LogDebug("Took immediate batch of {Count} events from buffer", batch.Count);
          return batch;
        }
        
        // If we don't have enough events, wait for at least one
        if (batch.Count == 0 && await _reader.WaitToReadAsync(linkedCts.Token))
        {
          // Fill the batch after waiting
          while (batch.Count < optimalBatchSize && _reader.TryRead(out var item))
          {
            batch.Add(item);
          }
        }
        
        if (batch.Count > 0)
        {
          _metrics.IncrementTaken(batch.Count);
          _metrics.IncrementBatchesTaken();
          
          // Report batch metrics to analytics if available
          _analyticsMetrics?.RecordHistogram("analytics.buffer.batch_size", batch.Count);
          _analyticsMetrics?.RecordHistogram("analytics.buffer.batch_wait_time", stopwatch.ElapsedMilliseconds);
          
          _logger.LogDebug("Took batch of {Count} events from buffer in {ElapsedMs}ms", 
            batch.Count, stopwatch.ElapsedMilliseconds);
        }
        
        return batch;
      }
      catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
      {
        // Timeout occurred, return what we have
        if (batch.Count > 0)
        {
          _metrics.IncrementTaken(batch.Count);
          _metrics.IncrementBatchesTaken();
        }
        return batch;
      }
      finally
      {
        _metrics.AddWaitTime(stopwatch.ElapsedMilliseconds);
        
        // Update analytics metrics for buffer utilization
        _analyticsMetrics?.SetGauge("analytics.buffer.utilization_percent", UtilizationPercent);
      }
    }

    
    public bool TryTake(out BufferedEvent? item, TimeSpan timeout = default)
    {
      ThrowIfDisposed();
      
      if (timeout == default)
      {
        // No timeout, immediate try
        if (_channel.Reader.TryRead(out item))
        {
          _metrics.IncrementTaken();
          return true;
        }
        
        item = null;
        return false;
      }
      else
      {
        // With timeout, use a more efficient approach
        var endTime = DateTime.UtcNow.Add(timeout);
        var spinWait = new SpinWait();
        
        while (DateTime.UtcNow < endTime)
        {
          if (_channel.Reader.TryRead(out item))
          {
            _metrics.IncrementTaken();
            return true;
          }
          
          // Check if there might be data available soon
          if (!_channel.Reader.Completion.IsCompleted)
          {
            spinWait.SpinOnce();
            
            // After spinning a bit, yield to prevent CPU hogging
            if (spinWait.Count > 10)
            {
              Thread.Yield();
              spinWait.Reset();
            }
          }
          else
          {
            break; // Channel is completed, no point waiting
          }
        }
        
        item = null;
        return false;
      }
    }
    
    public async Task<BufferedEvent?> TakeAsync(CancellationToken cancellationToken = default)
    {
      ThrowIfDisposed();
      
      var stopwatch = Stopwatch.StartNew();
      
      try
      {
        if (await _channel.Reader.WaitToReadAsync(cancellationToken))
        {
          if (_channel.Reader.TryRead(out var item))
          {
            _metrics.IncrementTaken();
            return item;
          }
        }
        
        return null;
      }
      catch (OperationCanceledException)
      {
        // When cancelled, return null instead of throwing
        return null;
      }
      finally
      {
        _metrics.AddWaitTime(stopwatch.ElapsedMilliseconds);
      }
    }
    
    public void Complete()
    {
      _channel.Writer.TryComplete();
      _logger.LogInformation("Buffer marked as complete - no more items can be added");
    }
    
    public async Task<IReadOnlyList<BufferedEvent>> DrainAsync(CancellationToken cancellationToken = default)
    {
      ThrowIfDisposed();
      
      var items = new List<BufferedEvent>();
      
      await foreach (var item in _channel.Reader.ReadAllAsync(cancellationToken))
      {
        items.Add(item);
      }
      
      if (items.Count > 0)
      {
        _metrics.IncrementTaken(items.Count);
        _logger.LogInformation("Drained {Count} items from buffer", items.Count);
      }
      
      return items;
    }
    
    private void ThrowIfDisposed()
    {
      if (_disposed)
        throw new ObjectDisposedException(nameof(ChannelEventBuffer));
    }
    
    public void Dispose()
    {
      if (_disposed) return;
      
      lock (_disposeLock)
      {
        if (_disposed) return;
        
        _disposed = true;
        
        // Complete the channel
        _channel.Writer.TryComplete();
        
        // Log final metrics
        var snapshot = _metrics.GetSnapshot();
        _logger.LogInformation(
          "Buffer disposed. Final metrics - Added: {Added}, Dropped: {Dropped}, Taken: {Taken}, Peak Size: {Peak}, Drop Rate: {DropRate:F2}%",
          snapshot.ItemsAdded,
          snapshot.ItemsDropped,
          snapshot.ItemsTaken,
          snapshot.PeakSize,
          snapshot.DropRate);
      }
    }
  }
}