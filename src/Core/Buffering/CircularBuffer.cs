using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Buffering
{
  /// <summary>
  /// Fixed-size circular buffer that overwrites oldest items when full.
  /// Optimized for scenarios where latest events are most important.
  /// </summary>
  public class CircularBuffer : IEventBuffer, IDisposable
  {
    private readonly BufferedEvent?[] _buffer;
    private readonly ILogger<CircularBuffer> _logger;
    private readonly BufferMetrics _metrics;
    private readonly int _capacity;
    private readonly ReaderWriterLockSlim _lock;
    
    private long _writePosition;
    private long _readPosition;
    private long _itemCount;
    private volatile bool _disposed;
    
    public CircularBuffer(int capacity, ILogger<CircularBuffer> logger)
    {
      if (capacity <= 0)
        throw new ArgumentException("Capacity must be greater than zero", nameof(capacity));
      
      _capacity = capacity;
      _buffer = new BufferedEvent?[capacity];
      _logger = logger ?? throw new ArgumentNullException(nameof(logger));
      _metrics = new BufferMetrics();
      _lock = new ReaderWriterLockSlim(LockRecursionPolicy.NoRecursion);
      
      _logger.LogInformation("CircularBuffer initialized with capacity {Capacity}", capacity);
    }
    
    public int Count
    {
      get
      {
        _lock.EnterReadLock();
        try
        {
          return (int)Math.Min(_itemCount, _capacity);
        }
        finally
        {
          _lock.ExitReadLock();
        }
      }
    }
    
    public int Capacity => _capacity;
    
    public IBufferMetrics Metrics => _metrics;
    
    public bool TryAdd(BufferedEvent @event)
    {
      ThrowIfDisposed();
      
      if (@event == null)
        throw new ArgumentNullException(nameof(@event));
      
      var stopwatch = Stopwatch.StartNew();
      
      _lock.EnterWriteLock();
      try
      {
        // Get the current write position
        var position = _writePosition % _capacity;
        
        // Check if we're overwriting an existing item
        var wasOverwrite = _buffer[position] != null && _itemCount >= _capacity;
        
        // Store the event
        _buffer[position] = @event;
        
        // Update positions
        _writePosition++;
        
        if (_itemCount < _capacity)
        {
          _itemCount++;
        }
        else
        {
          // We're overwriting, so move read position forward
          _readPosition++;
          _metrics.IncrementDropped(); // Count overwrites as drops
          _logger.LogDebug("Overwriting oldest event in circular buffer");
        }
        
        _metrics.IncrementAdded();
        return true;
      }
      finally
      {
        _lock.ExitWriteLock();
        _metrics.AddWaitTime(stopwatch.ElapsedMilliseconds);
      }
    }
    
    public Task<bool> TryAddAsync(BufferedEvent @event, CancellationToken cancellationToken = default)
    {
      // Circular buffer operations are fast enough to be synchronous
      return Task.FromResult(TryAdd(@event));
    }
    
    public bool TryTake(out BufferedEvent? item, TimeSpan timeout = default)
    {
      ThrowIfDisposed();
      
      if (timeout == default)
      {
        // No timeout, immediate try
        _lock.EnterWriteLock();
        try
        {
          if (_itemCount == 0)
          {
            item = null;
            return false;
          }
          
          var position = _readPosition % _capacity;
          item = _buffer[position];
          
          // Clear the position
          _buffer[position] = null;
          
          // Update positions
          _readPosition++;
          _itemCount--;
          
          if (item != null)
          {
            _metrics.IncrementTaken();
          }
          
          return item != null;
        }
        finally
        {
          _lock.ExitWriteLock();
        }
      }
      else
      {
        // With timeout, poll until item available or timeout
        var deadline = DateTime.UtcNow.Add(timeout);
        
        while (DateTime.UtcNow < deadline)
        {
          _lock.EnterWriteLock();
          try
          {
            if (_itemCount > 0)
            {
              var position = _readPosition % _capacity;
              item = _buffer[position];
              
              // Clear the position
              _buffer[position] = null;
              
              // Update positions
              _readPosition++;
              _itemCount--;
              
              if (item != null)
              {
                _metrics.IncrementTaken();
                return true;
              }
            }
          }
          finally
          {
            _lock.ExitWriteLock();
          }
          
          // Wait a bit before trying again
          Thread.Sleep(Math.Min(10, (int)(deadline - DateTime.UtcNow).TotalMilliseconds));
        }
        
        item = null;
        return false;
      }
    }
    
    public Task<BufferedEvent?> TakeAsync(CancellationToken cancellationToken = default)
    {
      TryTake(out var item, TimeSpan.Zero);
      return Task.FromResult(item);
    }
    
    public async Task<IReadOnlyList<BufferedEvent>> TakeBatchAsync(
      int maxSize,
      TimeSpan timeout,
      CancellationToken cancellationToken = default)
    {
      ThrowIfDisposed();
      
      if (maxSize <= 0)
        throw new ArgumentException("Max size must be greater than zero", nameof(maxSize));
      
      var batch = new List<BufferedEvent>(Math.Min(maxSize, _capacity));
      var stopwatch = Stopwatch.StartNew();
      var deadline = DateTime.UtcNow.Add(timeout);
      
      // For circular buffer, we'll poll with short delays
      while (batch.Count < maxSize && DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
      {
        _lock.EnterWriteLock();
        try
        {
          // Take as many items as we can in one lock
          while (batch.Count < maxSize && _itemCount > 0)
          {
            var position = _readPosition % _capacity;
            var item = _buffer[position];
            
            if (item != null)
            {
              batch.Add(item);
              _buffer[position] = null;
              _readPosition++;
              _itemCount--;
            }
          }
        }
        finally
        {
          _lock.ExitWriteLock();
        }
        
        // If we haven't filled the batch and haven't timed out, wait a bit
        if (batch.Count == 0 && DateTime.UtcNow < deadline)
        {
          await Task.Delay(Math.Min(10, (int)(deadline - DateTime.UtcNow).TotalMilliseconds), cancellationToken);
        }
        else
        {
          break; // We have items or we should exit
        }
      }
      
      if (batch.Count > 0)
      {
        _metrics.IncrementTaken(batch.Count);
        _metrics.IncrementBatchesTaken();
        _logger.LogDebug("Took batch of {Count} events from circular buffer", batch.Count);
      }
      
      _metrics.AddWaitTime(stopwatch.ElapsedMilliseconds);
      return batch;
    }
    
    public Task<IReadOnlyList<BufferedEvent>> DrainAsync(CancellationToken cancellationToken = default)
    {
      ThrowIfDisposed();
      
      var items = new List<BufferedEvent>();
      
      _lock.EnterWriteLock();
      try
      {
        while (_itemCount > 0)
        {
          var position = _readPosition % _capacity;
          var item = _buffer[position];
          
          if (item != null)
          {
            items.Add(item);
            _buffer[position] = null;
          }
          
          _readPosition++;
          _itemCount--;
        }
        
        if (items.Count > 0)
        {
          _metrics.IncrementTaken(items.Count);
          _logger.LogInformation("Drained {Count} items from circular buffer", items.Count);
        }
      }
      finally
      {
        _lock.ExitWriteLock();
      }
      
      return Task.FromResult<IReadOnlyList<BufferedEvent>>(items);
    }
    
    /// <summary>
    /// Get all items currently in the buffer without removing them
    /// </summary>
    public IReadOnlyList<BufferedEvent> PeekAll()
    {
      ThrowIfDisposed();
      
      var items = new List<BufferedEvent>();
      
      _lock.EnterReadLock();
      try
      {
        if (_itemCount == 0)
          return items;
        
        var currentPos = _readPosition;
        for (long i = 0; i < _itemCount; i++)
        {
          var position = (currentPos + i) % _capacity;
          var item = _buffer[position];
          if (item != null)
          {
            items.Add(item);
          }
        }
      }
      finally
      {
        _lock.ExitReadLock();
      }
      
      return items;
    }
    
    /// <summary>
    /// Clear all items from the buffer
    /// </summary>
    public void Clear()
    {
      ThrowIfDisposed();
      
      _lock.EnterWriteLock();
      try
      {
        Array.Clear(_buffer, 0, _buffer.Length);
        _readPosition = 0;
        _writePosition = 0;
        _itemCount = 0;
        
        _logger.LogInformation("Circular buffer cleared");
      }
      finally
      {
        _lock.ExitWriteLock();
      }
    }

    /// <summary>
    /// Checks if the buffer should trigger a flush based on configuration
    /// </summary>
    /// <returns>True if a flush should be triggered</returns>
    public bool ShouldTriggerFlush()
    {
      // For circular buffer, trigger flush when it's getting full (>75% capacity)
      return _itemCount > (_capacity * 0.75);
    }

    /// <summary>
    /// Marks that a flush was triggered (updates last flush time)
    /// </summary>
    public void MarkFlushTriggered()
    {
      // For circular buffer, no-op since it doesn't track flush timing
      // This is handled by the actual flush mechanism
    }
    
    private void ThrowIfDisposed()
    {
      if (_disposed)
        throw new ObjectDisposedException(nameof(CircularBuffer));
    }
    
    public void Dispose()
    {
      if (_disposed) return;
      
      _lock.EnterWriteLock();
      try
      {
        if (_disposed) return;
        
        _disposed = true;
        
        // Clear the buffer
        Array.Clear(_buffer, 0, _buffer.Length);
        
        // Log final metrics
        var snapshot = _metrics.GetSnapshot();
        _logger.LogInformation(
          "Circular buffer disposed. Final metrics - Added: {Added}, Overwrites: {Dropped}, Taken: {Taken}, Peak Size: {Peak}",
          snapshot.ItemsAdded,
          snapshot.ItemsDropped,
          snapshot.ItemsTaken,
          snapshot.PeakSize);
      }
      finally
      {
        _lock.ExitWriteLock();
        _lock.Dispose();
      }
    }
  }
}