using System;
using Critter.Analytics.Core.Buffering;

namespace Critter.Analytics.Core.Configuration
{
  public class RealTimeExportOptions
  {
    public int BufferSize { get; set; } = 10_000;
    
    public int BatchSize { get; set; } = 1_000;
    
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMinutes(1);
    
    public TimeSpan MaxBatchAge { get; set; } = TimeSpan.FromMinutes(2);
    
    public int OptimalFileSize { get; set; } = 50 * 1024 * 1024; // 50MB
    
    public int MaxConcurrentWrites { get; set; } = 3;
    
    public long MaxMemoryUsageMB { get; set; } = 500;
    
    public BufferFullStrategy BufferFullStrategy { get; set; } = BufferFullStrategy.DropOldest;
    
    /// <summary>
    /// Whether to include event headers in buffered events
    /// </summary>
    public bool IncludeHeaders { get; set; } = true;
    
    /// <summary>
    /// Batch size for Marten subscription processing
    /// </summary>
    public int SubscriptionBatchSize { get; set; } = 100;
    
    /// <summary>
    /// Daemon lock ID for Marten projections daemon
    /// </summary>
    public int DaemonLockId { get; set; } = 99999;
    
    // New properties for comprehensive configuration
    /// <summary>
    /// Backpressure threshold as percentage of buffer capacity
    /// </summary>
    public int BackpressureThresholdPercent { get; set; } = 80;
    
    /// <summary>
    /// Cooldown period after backpressure activation
    /// </summary>
    public TimeSpan BackpressureCooldownPeriod { get; set; } = TimeSpan.FromMinutes(1);
    
    /// <summary>
    /// Enable deduplication of events in the buffer
    /// </summary>
    public bool EnableDeduplication { get; set; } = true;
    
    /// <summary>
    /// Size of deduplication window
    /// </summary>
    public int DeduplicationWindowSize { get; set; } = 10000;
    
    /// <summary>
    /// Time window for deduplication
    /// </summary>
    public TimeSpan DeduplicationTimeWindow { get; set; } = TimeSpan.FromMinutes(10);
    
    public void Validate()
    {
      if (BufferSize <= 0)
        throw new ArgumentOutOfRangeException(nameof(BufferSize), "BufferSize must be positive");
      
      if (BatchSize <= 0)
        throw new ArgumentOutOfRangeException(nameof(BatchSize), "BatchSize must be positive");
      
      if (BatchSize > BufferSize)
        throw new ArgumentException("BatchSize cannot be greater than BufferSize");
      
      if (FlushInterval <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(FlushInterval), "FlushInterval must be positive");
      
      if (MaxBatchAge <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(MaxBatchAge), "MaxBatchAge must be positive");
      
      if (MaxBatchAge < FlushInterval)
        throw new ArgumentException("MaxBatchAge should be greater than or equal to FlushInterval");
      
      if (OptimalFileSize <= 0)
        throw new ArgumentOutOfRangeException(nameof(OptimalFileSize), "OptimalFileSize must be positive");
      
      if (MaxConcurrentWrites <= 0)
        throw new ArgumentOutOfRangeException(nameof(MaxConcurrentWrites), "MaxConcurrentWrites must be positive");
    }
  }
}