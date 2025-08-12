using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.Core.RealTime;

/// <summary>
/// Manages backpressure when system is under load
/// </summary>
public class BackpressureManager
{
  private readonly ILogger<BackpressureManager> _logger;
  private readonly BackpressureOptions _options;
  private readonly ITimeProvider _timeProvider;
  private readonly object _lock = new();
  
  // Metrics tracking
  private int _consecutiveWriteFailures;
  private int _consecutiveWriteSuccesses;
  private int _peakConsecutiveFailures; // Track peak for strategy determination
  private DateTime _lastWriteFailure = DateTime.MinValue;
  private DateTime _lastBackpressureActivation = DateTime.MinValue;
  private readonly Queue<WriteMetric> _recentWrites = new();
  private readonly TimeSpan _metricWindow = TimeSpan.FromMinutes(1);
  
  // System resource monitoring
  private readonly Process _currentProcess = Process.GetCurrentProcess();
  private long _lastGCMemory;
  private DateTime _lastGCCheck;

  public BackpressureManager(
    ILogger<BackpressureManager> logger,
    BackpressureOptions? options = null,
    ITimeProvider? timeProvider = null)
  {
    _logger = logger;
    _options = options ?? new BackpressureOptions();
    _timeProvider = timeProvider ?? new SystemTimeProvider();
    _lastGCCheck = _timeProvider.UtcNow;
  }

  /// <summary>
  /// Get current backpressure status
  /// </summary>
  public virtual Task<BackpressureStatus> GetStatusAsync()
  {
    lock (_lock)
    {
      var status = new BackpressureStatus();
      
      // Check memory pressure
      var memoryPressure = CheckMemoryPressure();
      if (memoryPressure.IsUnderPressure)
      {
        status.ShouldThrottle = true;
        status.Reason = $"Memory pressure: {memoryPressure.Reason}";
        status.ThrottleDelay = TimeSpan.FromMilliseconds(500);
        status.Strategy = BackpressureStrategy.SlowDown;
        return Task.FromResult(status);
      }

      // Check CPU pressure
      var cpuPressure = CheckCpuPressure();
      if (cpuPressure.IsUnderPressure)
      {
        status.ShouldThrottle = true;
        status.Reason = $"CPU pressure: {cpuPressure.Reason}";
        status.ThrottleDelay = TimeSpan.FromMilliseconds(200);
        status.Strategy = BackpressureStrategy.SlowDown;
        return Task.FromResult(status);
      }

      // Check if we're in cooldown period - during cooldown, ignore write performance temporarily
      if (IsInCooldownPeriod())
      {
        status.ShouldThrottle = true;
        status.Reason = "System in cooldown period after recent backpressure activation";
        status.ThrottleDelay = CalculateThrottleDelay();
        status.Strategy = DetermineStrategy();
        return Task.FromResult(status);
      }

      // Check write performance - only when not in cooldown
      var writePressure = CheckWritePerformance();
      if (writePressure.IsUnderPressure)
      {
        status.ShouldThrottle = true;
        status.Reason = $"Write performance degraded: {writePressure.Reason}";
        status.ThrottleDelay = CalculateThrottleDelay();
        status.Strategy = DetermineStrategy();
        return Task.FromResult(status);
      }

      // Always set strategy based on current state, even if not throttling
      status.Strategy = DetermineStrategy();
      return Task.FromResult(status);
    }
  }

  /// <summary>
  /// Record a successful write operation
  /// </summary>
  public virtual void RecordWriteSuccess(long bytesWritten = 0, TimeSpan? duration = null)
  {
    lock (_lock)
    {
      _consecutiveWriteSuccesses++;
      _consecutiveWriteFailures = 0;
      
      // If we're fully recovered (not in cooldown and have successes), reset peak failures
      if (!IsInCooldownPeriod() && _consecutiveWriteSuccesses >= 3)
      {
        _peakConsecutiveFailures = 0;
        _lastBackpressureActivation = DateTime.MinValue; // Clear cooldown when fully recovered
      }
      
      var metric = new WriteMetric
      {
        Timestamp = _timeProvider.UtcNow,
        Success = true,
        BytesWritten = bytesWritten,
        Duration = duration ?? TimeSpan.Zero
      };
      
      _recentWrites.Enqueue(metric);
      CleanupOldMetrics();
      
      _logger.LogDebug("Write success recorded. Consecutive successes: {Count}", _consecutiveWriteSuccesses);
    }
  }

  /// <summary>
  /// Record a failed write operation
  /// </summary>
  public virtual void RecordWriteFailure(Exception? exception = null)
  {
    lock (_lock)
    {
      _consecutiveWriteFailures++;
      _consecutiveWriteSuccesses = 0;
      _lastWriteFailure = _timeProvider.UtcNow;
      
      // Track peak failures for strategy determination
      _peakConsecutiveFailures = Math.Max(_peakConsecutiveFailures, _consecutiveWriteFailures);
      
      var metric = new WriteMetric
      {
        Timestamp = _timeProvider.UtcNow,
        Success = false,
        Exception = exception
      };
      
      _recentWrites.Enqueue(metric);
      CleanupOldMetrics();
      
      _logger.LogWarning("Write failure recorded. Consecutive failures: {Count}", _consecutiveWriteFailures);
      
      if (_consecutiveWriteFailures >= _options.FailureThreshold)
      {
        ActivateBackpressure("Too many consecutive write failures");
      }
    }
  }

  /// <summary>
  /// Record that backpressure was applied at the write level
  /// </summary>
  public virtual void RecordWriteBackpressure()
  {
    lock (_lock)
    {
      ActivateBackpressure("Write pipeline saturated");
    }
  }

  /// <summary>
  /// Get current metrics for monitoring
  /// </summary>
  public virtual BackpressureMetrics GetMetrics()
  {
    lock (_lock)
    {
      var recentMetrics = _recentWrites.Where(m => 
        _timeProvider.UtcNow - m.Timestamp < _metricWindow).ToList();
      
      return new BackpressureMetrics
      {
        ConsecutiveWriteFailures = _consecutiveWriteFailures,
        ConsecutiveWriteSuccesses = _consecutiveWriteSuccesses,
        RecentWriteCount = recentMetrics.Count,
        RecentFailureRate = recentMetrics.Any() 
          ? recentMetrics.Count(m => !m.Success) / (double)recentMetrics.Count 
          : 0,
        AverageWriteDuration = recentMetrics.Any(m => m.Success)
          ? TimeSpan.FromMilliseconds(recentMetrics
              .Where(m => m.Success)
              .Average(m => m.Duration.TotalMilliseconds))
          : TimeSpan.Zero,
        CurrentMemoryMB = GC.GetTotalMemory(false) / (1024 * 1024),
        IsBackpressureActive = IsInCooldownPeriod(),
        LastBackpressureActivation = _lastBackpressureActivation,
        CurrentStrategy = DetermineStrategy()
      };
    }
  }
  
  /// <summary>
  /// Apply strict throttling when extreme memory pressure is detected
  /// </summary>
  public virtual void ApplyStrictThrottling()
  {
    lock (_lock)
    {
      // Increase consecutive failures to trigger more aggressive backpressure
      _consecutiveWriteFailures = Math.Max(_consecutiveWriteFailures, _options.FailureThreshold * 2);
      _peakConsecutiveFailures = Math.Max(_peakConsecutiveFailures, _consecutiveWriteFailures);
      
      // Extend cooldown period for strict throttling
      _lastBackpressureActivation = _timeProvider.UtcNow;
      
      _logger.LogWarning(
        "Strict throttling applied due to extreme memory pressure. " +
        "Consecutive failures set to {Failures}, cooldown extended",
        _consecutiveWriteFailures);
    }
  }

  private ResourcePressure CheckMemoryPressure()
  {
    var currentMemory = GC.GetTotalMemory(false);
    var memoryMB = currentMemory / (1024 * 1024);
    
    if (memoryMB > _options.MemoryThresholdMB)
    {
      return new ResourcePressure
      {
        IsUnderPressure = true,
        Reason = $"Memory usage {memoryMB}MB exceeds threshold {_options.MemoryThresholdMB}MB"
      };
    }
    
    // Check for memory pressure from GC - more frequent Gen2 collections indicate pressure
    var gen2Collections = GC.CollectionCount(2);
    if (gen2Collections > _lastGCMemory + 5) // Too many Gen2 collections
    {
      _lastGCMemory = gen2Collections;
      return new ResourcePressure
      {
        IsUnderPressure = true,
        Reason = $"High GC pressure detected (Gen2: {gen2Collections})"
      };
    }
    
    return new ResourcePressure { IsUnderPressure = false };
  }

  private ResourcePressure CheckCpuPressure()
  {
    try
    {
      _currentProcess.Refresh();
      var cpuTime = _currentProcess.TotalProcessorTime;
      
      // Simple CPU check - can be enhanced with more sophisticated monitoring
      if (_currentProcess.WorkingSet64 > _options.MaxProcessMemoryBytes)
      {
        return new ResourcePressure
        {
          IsUnderPressure = true,
          Reason = $"Process memory {_currentProcess.WorkingSet64 / (1024 * 1024)}MB exceeds limit"
        };
      }
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "Failed to check CPU pressure");
    }
    
    return new ResourcePressure { IsUnderPressure = false };
  }

  private ResourcePressure CheckWritePerformance()
  {
    var recentMetrics = _recentWrites.Where(m => 
      DateTime.UtcNow - m.Timestamp < _metricWindow).ToList();
    
    if (!recentMetrics.Any())
    {
      return new ResourcePressure { IsUnderPressure = false };
    }
    
    // If we have sufficient consecutive successes, don't check failure rate temporarily
    if (_consecutiveWriteSuccesses >= 3)
    {
      // Still check for consecutive failures that might trigger new backpressure
      if (_consecutiveWriteFailures >= _options.FailureThreshold)
      {
        return new ResourcePressure
        {
          IsUnderPressure = true,
          Reason = $"Consecutive write failures: {_consecutiveWriteFailures}"
        };
      }
      // Skip failure rate check when we have consecutive successes
    }
    else
    {
      var failureRate = recentMetrics.Count(m => !m.Success) / (double)recentMetrics.Count;
      if (failureRate > _options.MaxFailureRate)
      {
        return new ResourcePressure
        {
          IsUnderPressure = true,
          Reason = $"Failure rate {failureRate:P} exceeds threshold {_options.MaxFailureRate:P}"
        };
      }
    }
    
    // Check write latency
    var successfulWrites = recentMetrics.Where(m => m.Success && m.Duration > TimeSpan.Zero).ToList();
    if (successfulWrites.Any())
    {
      var avgDuration = TimeSpan.FromMilliseconds(
        successfulWrites.Average(m => m.Duration.TotalMilliseconds));
      
      if (avgDuration > _options.MaxWriteDuration)
      {
        return new ResourcePressure
        {
          IsUnderPressure = true,
          Reason = $"Average write duration {avgDuration} exceeds threshold {_options.MaxWriteDuration}"
        };
      }
    }
    
    return new ResourcePressure { IsUnderPressure = false };
  }

  private void ActivateBackpressure(string reason)
  {
    _lastBackpressureActivation = _timeProvider.UtcNow;
    _logger.LogWarning("Backpressure activated: {Reason}", reason);
  }

  private bool IsInCooldownPeriod()
  {
    return _timeProvider.UtcNow - _lastBackpressureActivation < _options.CooldownPeriod;
  }

  private TimeSpan CalculateThrottleDelay()
  {
    // Use the maximum of current and peak failures for consistent delay calculation
    var failuresToConsider = Math.Max(_consecutiveWriteFailures, _peakConsecutiveFailures);
    
    // Exponential backoff based on consecutive failures
    var baseDelay = _options.BaseThrottleDelay.TotalMilliseconds;
    var delay = Math.Min(
      baseDelay * Math.Pow(2, failuresToConsider),
      _options.MaxThrottleDelay.TotalMilliseconds);
    
    return TimeSpan.FromMilliseconds(delay);
  }

  private BackpressureStrategy DetermineStrategy()
  {
    // Use the maximum of current and peak failures for strategy determination
    var failuresToConsider = Math.Max(_consecutiveWriteFailures, _peakConsecutiveFailures);
    
    // If no failures, no strategy needed
    if (failuresToConsider == 0)
    {
      return BackpressureStrategy.None;
    }
    
    // Determine strategy based on severity
    if (failuresToConsider >= _options.DropThreshold)
    {
      return BackpressureStrategy.Drop;
    }
    
    if (failuresToConsider >= _options.BufferThreshold)
    {
      return BackpressureStrategy.Buffer;
    }
    
    return BackpressureStrategy.SlowDown;
  }

  private void CleanupOldMetrics()
  {
    var cutoff = _timeProvider.UtcNow - _metricWindow;
    while (_recentWrites.Any() && _recentWrites.Peek().Timestamp < cutoff)
    {
      _recentWrites.Dequeue();
    }
  }

  private class WriteMetric
  {
    public DateTime Timestamp { get; init; }
    public bool Success { get; init; }
    public long BytesWritten { get; init; }
    public TimeSpan Duration { get; init; }
    public Exception? Exception { get; init; }
  }

  private class ResourcePressure
  {
    public bool IsUnderPressure { get; init; }
    public string Reason { get; init; } = string.Empty;
  }
}

/// <summary>
/// Backpressure configuration options
/// </summary>
public class BackpressureOptions
{
  public int FailureThreshold { get; set; } = 3;
  public int BufferThreshold { get; set; } = 5;
  public int DropThreshold { get; set; } = 10;
  public double MaxFailureRate { get; set; } = 0.3; // 30%
  public long MemoryThresholdMB { get; set; } = 500;
  public long MaxProcessMemoryBytes { get; set; } = 2L * 1024 * 1024 * 1024; // 2GB
  public TimeSpan MaxWriteDuration { get; set; } = TimeSpan.FromSeconds(5);
  public TimeSpan BaseThrottleDelay { get; set; } = TimeSpan.FromMilliseconds(100);
  public TimeSpan MaxThrottleDelay { get; set; } = TimeSpan.FromSeconds(30);
  public TimeSpan CooldownPeriod { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Current backpressure status
/// </summary>
public class BackpressureStatus
{
  public bool ShouldThrottle { get; set; }
  public string Reason { get; set; } = string.Empty;
  public TimeSpan ThrottleDelay { get; set; }
  public BackpressureStrategy Strategy { get; set; }
}

/// <summary>
/// Backpressure strategies
/// </summary>
public enum BackpressureStrategy
{
  None,
  SlowDown,
  Buffer,
  Drop
}

/// <summary>
/// Metrics for monitoring backpressure
/// </summary>
public class BackpressureMetrics
{
  public int ConsecutiveWriteFailures { get; init; }
  public int ConsecutiveWriteSuccesses { get; init; }
  public int RecentWriteCount { get; init; }
  public double RecentFailureRate { get; init; }
  public TimeSpan AverageWriteDuration { get; init; }
  public long CurrentMemoryMB { get; init; }
  public bool IsBackpressureActive { get; init; }
  public DateTime LastBackpressureActivation { get; init; }
  public BackpressureStrategy CurrentStrategy { get; init; }
}