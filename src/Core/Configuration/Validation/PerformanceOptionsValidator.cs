using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Validator for performance configuration with system resource considerations
  /// </summary>
  public class PerformanceOptionsValidator : AbstractValidator<PerformanceOptions>
  {
    public PerformanceOptionsValidator()
    {
      // Max parallel exports validation
      RuleFor(x => x.MaxParallelExports)
        .GreaterThan(0)
        .WithMessage("Max parallel exports must be greater than 0")
        .LessThanOrEqualTo(20)
        .WithMessage("Max parallel exports should not exceed 20 to avoid resource exhaustion");

      // Optimal parallel exports based on system resources
      RuleFor(x => x.MaxParallelExports)
        .LessThanOrEqualTo(Environment.ProcessorCount)
        .WithMessage($"Max parallel exports should not exceed CPU core count ({Environment.ProcessorCount}) for optimal performance")
        .WithSeverity(Severity.Warning);

      // Query batch size validation
      RuleFor(x => x.QueryBatchSize)
        .GreaterThan(100)
        .WithMessage("Query batch size must be greater than 100 for efficiency")
        .LessThanOrEqualTo(100_000)
        .WithMessage("Query batch size should not exceed 100,000 to avoid memory issues");

      // Optimal query batch size recommendations
      RuleFor(x => x.QueryBatchSize)
        .GreaterThanOrEqualTo(1_000)
        .WithMessage("Query batch size should be at least 1,000 for optimal database performance")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.QueryBatchSize)
        .LessThanOrEqualTo(25_000)
        .WithMessage("Query batch size should not exceed 25,000 for optimal memory usage")
        .WithSeverity(Severity.Warning);

      // Circuit breaker validation
      When(x => x.EnableCircuitBreaker, () =>
      {
        RuleFor(x => x.CircuitBreaker)
          .NotNull()
          .WithMessage("Circuit breaker configuration is required when enabled")
          .SetValidator(new CircuitBreakerOptionsValidator());
      });

      // Backpressure validation
      When(x => x.EnableBackpressure, () =>
      {
        RuleFor(x => x.Backpressure)
          .NotNull()
          .WithMessage("Backpressure configuration is required when enabled")
          .SetValidator(new BackpressureOptionsValidator());
      });

      // Query timeout validation
      RuleFor(x => x.QueryTimeout)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Query timeout must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(30))
        .WithMessage("Query timeout should not exceed 30 minutes");

      // Recommended query timeout
      RuleFor(x => x.QueryTimeout)
        .GreaterThanOrEqualTo(TimeSpan.FromSeconds(30))
        .WithMessage("Query timeout should be at least 30 seconds for complex queries")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.QueryTimeout)
        .LessThanOrEqualTo(TimeSpan.FromMinutes(10))
        .WithMessage("Query timeout should not exceed 10 minutes for responsive exports")
        .WithSeverity(Severity.Warning);

      // Export timeout validation
      RuleFor(x => x.ExportTimeout)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Export timeout must be greater than zero")
        .GreaterThan(x => x.QueryTimeout)
        .WithMessage("Export timeout must be greater than query timeout")
        .LessThanOrEqualTo(TimeSpan.FromHours(2))
        .WithMessage("Export timeout should not exceed 2 hours");

      // Memory limits validation
      RuleFor(x => x.MaxMemoryUsageBytes)
        .GreaterThan(100 * 1024 * 1024) // 100MB minimum
        .WithMessage("Max memory usage must be at least 100MB")
        .LessThanOrEqualTo(8L * 1024 * 1024 * 1024) // 8GB maximum
        .WithMessage("Max memory usage should not exceed 8GB");

      // Connection pool settings
      RuleFor(x => x.MaxDatabaseConnections)
        .GreaterThan(0)
        .WithMessage("Max database connections must be greater than 0")
        .LessThanOrEqualTo(100)
        .WithMessage("Max database connections should not exceed 100");

      RuleFor(x => x.MaxDatabaseConnections)
        .GreaterThanOrEqualTo(x => x.MaxParallelExports)
        .WithMessage("Max database connections should be at least equal to max parallel exports");

      // Retry configuration validation
      RuleFor(x => x.MaxRetryAttempts)
        .GreaterThanOrEqualTo(0)
        .WithMessage("Max retry attempts cannot be negative")
        .LessThanOrEqualTo(5)
        .WithMessage("Max retry attempts should not exceed 5 to avoid excessive delays");

      RuleFor(x => x.RetryBaseDelay)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Retry base delay must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(1))
        .WithMessage("Retry base delay should not exceed 1 minute");

      // Performance monitoring settings
      RuleFor(x => x.EnablePerformanceCounters)
        .Equal(true)
        .WithMessage("Performance counters should be enabled in production")
        .WithSeverity(Severity.Warning);

      // Resource utilization warnings
      RuleFor(x => x)
        .Must(ValidateResourceUtilization)
        .WithMessage("Configuration may result in high resource utilization. Consider reducing parallelism or batch sizes.")
        .WithSeverity(Severity.Warning);
    }

    private static bool ValidateResourceUtilization(PerformanceOptions options)
    {
      // Estimate total memory usage
      var estimatedMemoryUsage = (long)options.MaxParallelExports * options.QueryBatchSize * 1024; // Assume 1KB per record
      
      // Check if estimated usage is reasonable (less than max memory limit)
      return estimatedMemoryUsage <= options.MaxMemoryUsageBytes * 0.8; // 80% threshold
    }
  }

  /// <summary>
  /// Validator for circuit breaker configuration
  /// </summary>
  public class CircuitBreakerOptionsValidator : AbstractValidator<CircuitBreakerOptions>
  {
    public CircuitBreakerOptionsValidator()
    {
      RuleFor(x => x.FailureThreshold)
        .GreaterThan(0)
        .WithMessage("Failure threshold must be greater than 0")
        .LessThanOrEqualTo(20)
        .WithMessage("Failure threshold should not exceed 20");

      RuleFor(x => x.TimeoutDuration)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Timeout duration must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(30))
        .WithMessage("Timeout duration should not exceed 30 minutes");

      RuleFor(x => x.ResetTimeout)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Reset timeout must be greater than zero")
        .GreaterThan(x => x.TimeoutDuration)
        .WithMessage("Reset timeout should be greater than timeout duration")
        .LessThanOrEqualTo(TimeSpan.FromHours(1))
        .WithMessage("Reset timeout should not exceed 1 hour");

      RuleFor(x => x.SamplingDuration)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Sampling duration must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(10))
        .WithMessage("Sampling duration should not exceed 10 minutes");
    }
  }

  /// <summary>
  /// Validator for backpressure configuration
  /// </summary>
  public class BackpressureOptionsValidator : AbstractValidator<BackpressureOptions>
  {
    public BackpressureOptionsValidator()
    {
      RuleFor(x => x.ThresholdPercent)
        .GreaterThan(0)
        .WithMessage("Threshold percent must be greater than 0")
        .LessThanOrEqualTo(100)
        .WithMessage("Threshold percent cannot exceed 100");

      RuleFor(x => x.ThresholdPercent)
        .GreaterThanOrEqualTo(70)
        .WithMessage("Threshold percent should be at least 70% for effective backpressure")
        .WithSeverity(Severity.Warning);

      RuleFor(x => x.CooldownPeriod)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Cooldown period must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromMinutes(10))
        .WithMessage("Cooldown period should not exceed 10 minutes");

      RuleFor(x => x.MaxQueueSize)
        .GreaterThan(0)
        .WithMessage("Max queue size must be greater than 0")
        .LessThanOrEqualTo(1_000_000)
        .WithMessage("Max queue size should not exceed 1 million items");
    }
  }
}