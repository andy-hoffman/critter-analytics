using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.Core.RealTime;

/// <summary>
/// Dynamically adjusts batch sizes based on system throughput and performance
/// </summary>
public class AdaptiveBatching
{
  private readonly ILogger<AdaptiveBatching> _logger;
  private readonly AdaptiveBatchingOptions _options;
  private readonly ITimeProvider _timeProvider;
  private readonly object _lock = new();
  
  // Current state
  private int _currentBatchSize;
  private double _currentThroughput;
  private DateTime _lastAdjustment;
  
  // Performance tracking
  private readonly Queue<ThroughputSample> _throughputHistory = new();
  private readonly Queue<PerformanceSample> _performanceHistory = new();
  private readonly TimeSpan _sampleWindow = TimeSpan.FromMinutes(5);
  
  // Adjustment tracking
  private int _consecutiveIncreases;
  private int _consecutiveDecreases;
  private double _bestThroughput;
  private int _bestBatchSize;

  public AdaptiveBatching(
    ILogger<AdaptiveBatching> logger,
    AdaptiveBatchingOptions? options = null,
    ITimeProvider? timeProvider = null)
  {
    _logger = logger;
    _options = options ?? new AdaptiveBatchingOptions();
    _timeProvider = timeProvider ?? new SystemTimeProvider();
    _currentBatchSize = _options.InitialBatchSize;
    _bestBatchSize = _currentBatchSize;
    _lastAdjustment = _timeProvider.UtcNow;
  }

  /// <summary>
  /// Get the current optimal batch size
  /// </summary>
  public virtual int GetOptimalBatchSize()
  {
    lock (_lock)
    {
      // Adjust batch size if enough time has passed
      if (ShouldAdjust())
      {
        AdjustBatchSize();
      }
      
      return _currentBatchSize;
    }
  }

  /// <summary>
  /// Record that a batch was read from the buffer
  /// </summary>
  public virtual void RecordBatchRead(int eventCount)
  {
    lock (_lock)
    {
      var sample = new ThroughputSample
      {
        Timestamp = _timeProvider.UtcNow,
        EventCount = eventCount,
        BatchSize = _currentBatchSize
      };
      
      _throughputHistory.Enqueue(sample);
      CleanupOldSamples();
      
      UpdateThroughput();
    }
  }

  /// <summary>
  /// Record that a batch was flushed
  /// </summary>
  public virtual void RecordFlush(int eventCount, TimeSpan timeSinceLastFlush)
  {
    lock (_lock)
    {
      if (timeSinceLastFlush > TimeSpan.Zero)
      {
        var throughput = eventCount / timeSinceLastFlush.TotalSeconds;
        
        var sample = new ThroughputSample
        {
          Timestamp = _timeProvider.UtcNow,
          EventCount = eventCount,
          BatchSize = _currentBatchSize,
          Throughput = throughput
        };
        
        _throughputHistory.Enqueue(sample);
        CleanupOldSamples();
        
        _logger.LogDebug("Flush recorded: {EventCount} events, throughput: {Throughput:F2} events/sec",
          eventCount, throughput);
      }
    }
  }

  /// <summary>
  /// Record write performance metrics
  /// </summary>
  public virtual void RecordWritePerformance(int eventCount, TimeSpan duration, long bytesWritten)
  {
    lock (_lock)
    {
      var sample = new PerformanceSample
      {
        Timestamp = _timeProvider.UtcNow,
        EventCount = eventCount,
        Duration = duration,
        BytesWritten = bytesWritten,
        EventsPerSecond = duration > TimeSpan.Zero ? eventCount / duration.TotalSeconds : 0,
        BytesPerSecond = duration > TimeSpan.Zero ? bytesWritten / duration.TotalSeconds : 0
      };
      
      _performanceHistory.Enqueue(sample);
      CleanupOldSamples();
      
      // Update best throughput if this is better
      if (sample.EventsPerSecond > _bestThroughput)
      {
        _bestThroughput = sample.EventsPerSecond;
        _bestBatchSize = _currentBatchSize;
        _logger.LogInformation("New best throughput: {Throughput:F2} events/sec at batch size {BatchSize}",
          _bestThroughput, _bestBatchSize);
      }
    }
  }

  /// <summary>
  /// Get current throughput in events per second
  /// </summary>
  public virtual double GetCurrentThroughput()
  {
    lock (_lock)
    {
      return _currentThroughput;
    }
  }

  /// <summary>
  /// Get statistics about adaptive batching
  /// </summary>
  public virtual AdaptiveBatchingStatistics GetStatistics()
  {
    lock (_lock)
    {
      var recentSamples = _throughputHistory
        .Where(s => _timeProvider.UtcNow - s.Timestamp < _sampleWindow)
        .ToList();
      
      var recentPerformance = _performanceHistory
        .Where(s => _timeProvider.UtcNow - s.Timestamp < _sampleWindow)
        .ToList();
      
      return new AdaptiveBatchingStatistics
      {
        CurrentBatchSize = _currentBatchSize,
        CurrentThroughput = _currentThroughput,
        BestBatchSize = _bestBatchSize,
        BestThroughput = _bestThroughput,
        AverageThroughput = recentSamples.Any() && recentSamples.Any(s => s.Throughput > 0)
          ? recentSamples.Where(s => s.Throughput > 0).Average(s => s.Throughput)
          : 0,
        AverageLatency = recentPerformance.Any()
          ? TimeSpan.FromMilliseconds(recentPerformance.Average(s => s.Duration.TotalMilliseconds))
          : TimeSpan.Zero,
        TotalEventsProcessed = recentSamples.Sum(s => s.EventCount),
        TotalBytesWritten = recentPerformance.Sum(s => s.BytesWritten),
        LastAdjustment = _lastAdjustment,
        ConsecutiveIncreases = _consecutiveIncreases,
        ConsecutiveDecreases = _consecutiveDecreases
      };
    }
  }

  /// <summary>
  /// Reset adaptive batching to initial state
  /// </summary>
  public virtual void Reset()
  {
    lock (_lock)
    {
      _currentBatchSize = _options.InitialBatchSize;
      _currentThroughput = 0;
      _consecutiveIncreases = 0;
      _consecutiveDecreases = 0;
      _throughputHistory.Clear();
      _performanceHistory.Clear();
      _lastAdjustment = _timeProvider.UtcNow;
      
      _logger.LogInformation("Adaptive batching reset to initial batch size {BatchSize}", _currentBatchSize);
    }
  }
  
  /// <summary>
  /// Manually reduce batch size for memory pressure management
  /// </summary>
  public virtual void ReduceBatchSize()
  {
    lock (_lock)
    {
      var oldSize = _currentBatchSize;
      _currentBatchSize = Math.Max(
        _options.MinBatchSize,
        (int)(_currentBatchSize * 0.75)); // Reduce by 25%
      
      if (oldSize != _currentBatchSize)
      {
        _consecutiveDecreases++;
        _consecutiveIncreases = 0;
        _lastAdjustment = _timeProvider.UtcNow;
        
        _logger.LogInformation(
          "Reduced batch size from {OldSize} to {NewSize} due to memory pressure",
          oldSize, _currentBatchSize);
      }
    }
  }
  
  /// <summary>
  /// Manually increase batch size when memory pressure is low
  /// </summary>
  public virtual void IncreaseBatchSize()
  {
    lock (_lock)
    {
      // Only increase if we haven't adjusted recently
      if (_timeProvider.UtcNow - _lastAdjustment < TimeSpan.FromSeconds(10))
      {
        return;
      }
      
      var oldSize = _currentBatchSize;
      _currentBatchSize = Math.Min(
        _options.MaxBatchSize,
        (int)(_currentBatchSize * 1.1)); // Increase by 10%
      
      if (oldSize != _currentBatchSize)
      {
        _consecutiveIncreases++;
        _consecutiveDecreases = 0;
        _lastAdjustment = _timeProvider.UtcNow;
        
        _logger.LogDebug(
          "Increased batch size from {OldSize} to {NewSize} due to low memory pressure",
          oldSize, _currentBatchSize);
      }
    }
  }

  private bool ShouldAdjust()
  {
    // Don't adjust too frequently
    if (_timeProvider.UtcNow - _lastAdjustment < _options.AdjustmentInterval)
    {
      return false;
    }
    
    // Need enough samples to make a decision - check both throughput and performance history
    var recentThroughputSamples = _throughputHistory
      .Where(s => _timeProvider.UtcNow - s.Timestamp < TimeSpan.FromMinutes(1))
      .ToList();
    
    var recentPerformanceSamples = _performanceHistory
      .Where(s => _timeProvider.UtcNow - s.Timestamp < TimeSpan.FromMinutes(1))
      .ToList();
    
    return recentThroughputSamples.Count >= _options.MinSamplesForAdjustment ||
           recentPerformanceSamples.Count >= _options.MinSamplesForAdjustment;
  }

  private void AdjustBatchSize()
  {
    var recentPerformance = _performanceHistory
      .Where(s => _timeProvider.UtcNow - s.Timestamp < TimeSpan.FromMinutes(1))
      .ToList();
    
    if (!recentPerformance.Any())
    {
      return;
    }
    
    var avgLatency = TimeSpan.FromMilliseconds(
      recentPerformance.Average(s => s.Duration.TotalMilliseconds));
    var avgThroughput = recentPerformance.Average(s => s.EventsPerSecond);
    
    // Determine adjustment direction
    var adjustment = DetermineAdjustment(avgLatency, avgThroughput);
    
    if (adjustment != 0)
    {
      var oldSize = _currentBatchSize;
      _currentBatchSize = Math.Clamp(
        _currentBatchSize + adjustment,
        _options.MinBatchSize,
        _options.MaxBatchSize);
      
      if (adjustment > 0)
      {
        _consecutiveIncreases++;
        _consecutiveDecreases = 0;
      }
      else
      {
        _consecutiveDecreases++;
        _consecutiveIncreases = 0;
      }
      
      _lastAdjustment = _timeProvider.UtcNow;
      
      _logger.LogInformation(
        "Adjusted batch size from {OldSize} to {NewSize} (latency: {Latency}ms, throughput: {Throughput:F2} events/sec)",
        oldSize, _currentBatchSize, avgLatency.TotalMilliseconds, avgThroughput);
    }
  }

  private int DetermineAdjustment(TimeSpan avgLatency, double avgThroughput)
  {
    // If latency is too high, decrease batch size
    if (avgLatency > _options.TargetLatency)
    {
      var latencyRatio = avgLatency.TotalMilliseconds / _options.TargetLatency.TotalMilliseconds;
      if (latencyRatio > 2)
      {
        return -_options.LargeAdjustmentStep; // Large decrease
      }
      return -_options.SmallAdjustmentStep; // Small decrease
    }
    
    // If throughput is decreasing, try different batch size
    if (avgThroughput < _currentThroughput * 0.9)
    {
      // If we've been increasing, try decreasing
      if (_consecutiveIncreases > 2)
      {
        return -_options.SmallAdjustmentStep;
      }
      // If we've been decreasing, try increasing
      if (_consecutiveDecreases > 2)
      {
        return _options.SmallAdjustmentStep;
      }
    }
    
    // If performance is good and stable, try increasing for better throughput
    if (avgLatency < _options.TargetLatency * 0.5 && avgThroughput > 0)
    {
      return _options.SmallAdjustmentStep;
    }
    
    // If latency is good (but not excellent), still try to increase slightly
    if (avgLatency < _options.TargetLatency * 0.8 && avgThroughput > 0)
    {
      return _options.SmallAdjustmentStep;
    }
    
    // Use hill climbing to find optimal size
    if (_currentBatchSize < _bestBatchSize * 0.9)
    {
      return _options.SmallAdjustmentStep; // Move toward best known size
    }
    if (_currentBatchSize > _bestBatchSize * 1.1)
    {
      return -_options.SmallAdjustmentStep; // Move toward best known size
    }
    
    return 0; // No adjustment needed
  }

  private void UpdateThroughput()
  {
    var recentSamples = _throughputHistory
      .Where(s => _timeProvider.UtcNow - s.Timestamp < TimeSpan.FromMinutes(1))
      .ToList();
    
    if (recentSamples.Any())
    {
      var totalEvents = recentSamples.Sum(s => s.EventCount);
      var timeSpan = _timeProvider.UtcNow - recentSamples.Min(s => s.Timestamp);
      
      if (timeSpan > TimeSpan.Zero)
      {
        _currentThroughput = totalEvents / timeSpan.TotalSeconds;
      }
    }
  }

  private void CleanupOldSamples()
  {
    var cutoff = _timeProvider.UtcNow - _sampleWindow;
    
    while (_throughputHistory.Any() && _throughputHistory.Peek().Timestamp < cutoff)
    {
      _throughputHistory.Dequeue();
    }
    
    while (_performanceHistory.Any() && _performanceHistory.Peek().Timestamp < cutoff)
    {
      _performanceHistory.Dequeue();
    }
  }

  private class ThroughputSample
  {
    public DateTime Timestamp { get; init; }
    public int EventCount { get; init; }
    public int BatchSize { get; init; }
    public double Throughput { get; init; }
  }

  private class PerformanceSample
  {
    public DateTime Timestamp { get; init; }
    public int EventCount { get; init; }
    public TimeSpan Duration { get; init; }
    public long BytesWritten { get; init; }
    public double EventsPerSecond { get; init; }
    public double BytesPerSecond { get; init; }
  }
}

/// <summary>
/// Configuration options for adaptive batching
/// </summary>
public class AdaptiveBatchingOptions
{
  public int InitialBatchSize { get; set; } = 1000;
  public int MinBatchSize { get; set; } = 100;
  public int MaxBatchSize { get; set; } = 10000;
  public int SmallAdjustmentStep { get; set; } = 100;
  public int LargeAdjustmentStep { get; set; } = 500;
  public TimeSpan TargetLatency { get; set; } = TimeSpan.FromSeconds(1);
  public TimeSpan AdjustmentInterval { get; set; } = TimeSpan.FromSeconds(30);
  public int MinSamplesForAdjustment { get; set; } = 10;
}

/// <summary>
/// Statistics about adaptive batching performance
/// </summary>
public class AdaptiveBatchingStatistics
{
  public int CurrentBatchSize { get; init; }
  public double CurrentThroughput { get; init; }
  public int BestBatchSize { get; init; }
  public double BestThroughput { get; init; }
  public double AverageThroughput { get; init; }
  public TimeSpan AverageLatency { get; init; }
  public long TotalEventsProcessed { get; init; }
  public long TotalBytesWritten { get; init; }
  public DateTime LastAdjustment { get; init; }
  public int ConsecutiveIncreases { get; init; }
  public int ConsecutiveDecreases { get; init; }
}