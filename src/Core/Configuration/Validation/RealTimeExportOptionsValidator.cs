using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Validator for real-time export configuration with performance-focused rules
  /// </summary>
  public class RealTimeExportOptionsValidator : AbstractValidator<RealTimeExportOptions>
  {
    public RealTimeExportOptionsValidator()
    {
      // Buffer size validation
      RuleFor(x => x.BufferSize)
        .GreaterThan(100)
        .WithMessage("Buffer size must be greater than 100 events")
        .LessThanOrEqualTo(1_000_000)
        .WithMessage("Buffer size should not exceed 1 million events to avoid excessive memory usage");

      // Optimal buffer size recommendations
      RuleFor(x => x.BufferSize)
        .GreaterThanOrEqualTo(1000)
        .WithMessage("Buffer size should be at least 1000 events for optimal performance")
        .WithSeverity(Severity.Warning);

      // Batch size validation
      RuleFor(x => x.BatchSize)
        .GreaterThan(1)
        .WithMessage("Batch size must be greater than 1")
        .LessThanOrEqualTo(x => x.BufferSize)
        .WithMessage("Batch size cannot exceed buffer size");

      // Optimal batch size recommendations
      RuleFor(x => x.BatchSize)
        .GreaterThanOrEqualTo(100)
        .WithMessage("Batch size should be at least 100 events for optimal throughput")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.BatchSize)
        .LessThanOrEqualTo(x => x.BufferSize / 10)
        .WithMessage("Batch size should not exceed 10% of buffer size for optimal memory usage")
        .WithSeverity(Severity.Warning);

      // Flush interval validation
      RuleFor(x => x.FlushInterval)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Flush interval must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(30))
        .WithMessage("Flush interval should not exceed 30 minutes to avoid data loss");

      // Optimal flush interval recommendations
      RuleFor(x => x.FlushInterval)
        .GreaterThanOrEqualTo(TimeSpan.FromSeconds(10))
        .WithMessage("Flush interval should be at least 10 seconds to avoid excessive I/O")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.FlushInterval)
        .LessThanOrEqualTo(TimeSpan.FromMinutes(5))
        .WithMessage("Flush interval should not exceed 5 minutes for near real-time processing")
        .WithSeverity(Severity.Warning);

      // Max batch age validation
      RuleFor(x => x.MaxBatchAge)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Max batch age must be greater than zero")
        .GreaterThanOrEqualTo(x => x.FlushInterval)
        .WithMessage("Max batch age must be at least as long as flush interval")
        .LessThanOrEqualTo(TimeSpan.FromHours(1))
        .WithMessage("Max batch age should not exceed 1 hour");

      // Optimal file size validation
      RuleFor(x => x.OptimalFileSize)
        .GreaterThan(1024 * 1024) // 1MB minimum
        .WithMessage("Optimal file size must be at least 1MB")
        .LessThanOrEqualTo(1024 * 1024 * 1024) // 1GB maximum
        .WithMessage("Optimal file size should not exceed 1GB");

      // Recommended file size range
      RuleFor(x => x.OptimalFileSize)
        .GreaterThanOrEqualTo(10 * 1024 * 1024) // 10MB
        .WithMessage("Optimal file size should be at least 10MB for good compression ratios")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.OptimalFileSize)
        .LessThanOrEqualTo(200 * 1024 * 1024) // 200MB
        .WithMessage("Optimal file size should not exceed 200MB for manageable query performance")
        .WithSeverity(Severity.Warning);

      // Max concurrent writes validation
      RuleFor(x => x.MaxConcurrentWrites)
        .GreaterThan(0)
        .WithMessage("Max concurrent writes must be greater than 0")
        .LessThanOrEqualTo(20)
        .WithMessage("Max concurrent writes should not exceed 20 to avoid overwhelming storage");

      // Optimal concurrency recommendations
      RuleFor(x => x.MaxConcurrentWrites)
        .GreaterThanOrEqualTo(2)
        .WithMessage("Max concurrent writes should be at least 2 for optimal throughput")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.MaxConcurrentWrites)
        .LessThanOrEqualTo(Environment.ProcessorCount * 2)
        .WithMessage($"Max concurrent writes should not exceed {Environment.ProcessorCount * 2} (2x CPU cores) for optimal resource utilization")
        .WithSeverity(Severity.Warning);

      // Cross-validation rules
      RuleFor(x => x)
        .Must(ValidateMemoryUsage)
        .WithMessage("Configuration may result in excessive memory usage. Consider reducing buffer size or batch size.");

      // Backpressure configuration validation
      RuleFor(x => x.BackpressureThresholdPercent)
        .InclusiveBetween(50, 95)
        .WithMessage("Backpressure threshold must be between 50% and 95%");

      RuleFor(x => x.BackpressureCooldownPeriod)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Backpressure cooldown period must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(10))
        .WithMessage("Backpressure cooldown period should not exceed 10 minutes");

      // Deduplication settings validation
      RuleFor(x => x.DeduplicationWindowSize)
        .GreaterThan(0)
        .When(x => x.EnableDeduplication)
        .WithMessage("Deduplication window size must be greater than 0 when deduplication is enabled")
        .LessThanOrEqualTo(100_000)
        .When(x => x.EnableDeduplication)
        .WithMessage("Deduplication window size should not exceed 100,000 events");

      RuleFor(x => x.DeduplicationTimeWindow)
        .GreaterThan(TimeSpan.Zero)
        .When(x => x.EnableDeduplication)
        .WithMessage("Deduplication time window must be greater than zero when deduplication is enabled")
        .LessThanOrEqualTo(TimeSpan.FromHours(24))
        .When(x => x.EnableDeduplication)
        .WithMessage("Deduplication time window should not exceed 24 hours");
    }

    private static bool ValidateMemoryUsage(RealTimeExportOptions options)
    {
      // Rough estimation: assume average event size of 1KB
      const int avgEventSize = 1024;
      var estimatedMemoryUsage = options.BufferSize * avgEventSize;
      
      // Warn if estimated memory usage exceeds 100MB
      return estimatedMemoryUsage <= 100 * 1024 * 1024;
    }
  }
}