using System;

namespace Critter.Analytics.Core.Configuration
{
  public class PerformanceOptions
  {
    public int MaxParallelExports { get; set; } = 3;
    
    public int QueryBatchSize { get; set; } = 10_000;
    
    public bool EnableCircuitBreaker { get; set; } = true;
    
    public CircuitBreakerOptions CircuitBreaker { get; set; } = new();
    
    public bool EnableBackpressure { get; set; } = true;
    
    public BackpressureOptions Backpressure { get; set; } = new();
    
    // Additional properties for comprehensive configuration
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromMinutes(5);
    
    public TimeSpan ExportTimeout { get; set; } = TimeSpan.FromMinutes(15);
    
    public long MaxMemoryUsageBytes { get; set; } = 1024L * 1024 * 1024; // 1GB
    
    public int MaxDatabaseConnections { get; set; } = 10;
    
    public int MaxRetryAttempts { get; set; } = 3;
    
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);
    
    public bool EnablePerformanceCounters { get; set; } = true;
    
    public void Validate()
    {
      if (MaxParallelExports <= 0)
        throw new ArgumentOutOfRangeException(nameof(MaxParallelExports), "MaxParallelExports must be positive");
      
      if (QueryBatchSize <= 0)
        throw new ArgumentOutOfRangeException(nameof(QueryBatchSize), "QueryBatchSize must be positive");
      
      CircuitBreaker?.Validate();
      Backpressure?.Validate();
    }
  }
  
  public class CircuitBreakerOptions
  {
    public int FailureThreshold { get; set; } = 5;
    
    public TimeSpan RecoveryTimeout { get; set; } = TimeSpan.FromMinutes(1);
    
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromMinutes(2);
    
    public int MinimumThroughput { get; set; } = 10;
    
    // Additional properties to match validator expectations
    public TimeSpan TimeoutDuration { get; set; } = TimeSpan.FromMinutes(1);
    
    public TimeSpan ResetTimeout { get; set; } = TimeSpan.FromMinutes(5);
    
    public void Validate()
    {
      if (FailureThreshold <= 0)
        throw new ArgumentOutOfRangeException(nameof(FailureThreshold), "FailureThreshold must be positive");
      
      if (RecoveryTimeout <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(RecoveryTimeout), "RecoveryTimeout must be positive");
      
      if (SamplingDuration <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(SamplingDuration), "SamplingDuration must be positive");
      
      if (MinimumThroughput <= 0)
        throw new ArgumentOutOfRangeException(nameof(MinimumThroughput), "MinimumThroughput must be positive");
    }
  }
  
  public class BackpressureOptions
  {
    public double HighWaterMark { get; set; } = 0.8;
    
    public double LowWaterMark { get; set; } = 0.6;
    
    public TimeSpan ThrottleDelay { get; set; } = TimeSpan.FromMilliseconds(100);
    
    // Additional properties to match validator expectations
    public int ThresholdPercent { get; set; } = 80;
    
    public TimeSpan CooldownPeriod { get; set; } = TimeSpan.FromMinutes(1);
    
    public int MaxQueueSize { get; set; } = 100000;
    
    public void Validate()
    {
      if (HighWaterMark <= 0 || HighWaterMark > 1)
        throw new ArgumentOutOfRangeException(nameof(HighWaterMark), "HighWaterMark must be between 0 and 1");
      
      if (LowWaterMark <= 0 || LowWaterMark > 1)
        throw new ArgumentOutOfRangeException(nameof(LowWaterMark), "LowWaterMark must be between 0 and 1");
      
      if (LowWaterMark >= HighWaterMark)
        throw new ArgumentException("LowWaterMark must be less than HighWaterMark");
      
      if (ThrottleDelay < TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(ThrottleDelay), "ThrottleDelay cannot be negative");
    }
  }
}