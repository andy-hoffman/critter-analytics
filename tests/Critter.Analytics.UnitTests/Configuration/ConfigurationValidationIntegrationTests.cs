using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Configuration.Validation;
using Critter.Analytics.Core.Models;
using Xunit;

namespace Critter.Analytics.UnitTests.Configuration
{
  /// <summary>
  /// Integration tests for the complete configuration validation system
  /// </summary>
  public class ConfigurationValidationIntegrationTests
  {
    private readonly IServiceProvider _serviceProvider;

    public ConfigurationValidationIntegrationTests()
    {
      var services = new ServiceCollection();
      services.AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Debug));
      
      // Add validators
      services.AddScoped<IValidator<AnalyticsOptions>, AnalyticsOptionsValidator>();
      services.AddScoped<IValidator<StorageOptions>, StorageOptionsValidator>();
      services.AddScoped<IValidator<ExportSchedule>, ExportScheduleValidator>();
      services.AddScoped<IValidator<RealTimeExportOptions>, RealTimeExportOptionsValidator>();
      services.AddScoped<IValidator<PerformanceOptions>, PerformanceOptionsValidator>();
      services.AddScoped<IValidator<EventFilterConfiguration>, EventFilterConfigurationValidator>();
      services.AddScoped<IValidator<AggregateExportOptions>, AggregateExportOptionsValidator>();
      
      _serviceProvider = services.BuildServiceProvider();
    }

    [Fact]
    public void ValidConfiguration_PassesAllValidators()
    {
      // Arrange
      var options = CreateValidConfiguration();
      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.True(result.IsValid, $"Validation failed: {string.Join("; ", result.Errors.Select(e => e.ErrorMessage))}");
    }

    [Fact]
    public void ConfigurationWithNoExportTypes_FailsValidation()
    {
      // Arrange
      var options = CreateValidConfiguration();
      options.EnableEventStreamExport = false;
      options.EnableAggregateExport = false;
      options.EnableTimeSeriesExport = false;

      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.False(result.IsValid);
      Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("At least one export type"));
    }

    [Fact]
    public void ConfigurationWithInvalidStorageProvider_FailsValidation()
    {
      // Arrange
      var options = CreateValidConfiguration();
      options.Storage.Provider = StorageProvider.S3;
      options.Storage.BucketName = null; // Invalid for S3

      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.False(result.IsValid);
      Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("Bucket name is required"));
    }

    [Fact]
    public void ConfigurationWithInvalidSchedule_FailsValidation()
    {
      // Arrange
      var options = CreateValidConfiguration();
      options.Schedules.Add(new ExportSchedule
      {
        Name = "invalid-schedule",
        Type = ExportType.Incremental,
        // No scheduling mechanism defined
        LookbackWindow = TimeSpan.FromMinutes(5)
      });

      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.False(result.IsValid);
      Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("Exactly one scheduling mechanism"));
    }

    [Fact]
    public void ConfigurationWithDuplicateScheduleNames_FailsValidation()
    {
      // Arrange
      var options = CreateValidConfiguration();
      options.Schedules.Add(new ExportSchedule
      {
        Name = "test-schedule", // Same name as existing schedule
        Type = ExportType.Full,
        DailyAt = new TimeOnly(3, 0),
        LookbackWindow = TimeSpan.FromMinutes(5)
      });

      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.False(result.IsValid);
      Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("Schedule names must be unique"));
    }

    [Fact]
    public void ConfigurationWithExcessiveMemoryUsage_ProducesWarning()
    {
      // Arrange
      var options = CreateValidConfiguration();
      options.RealTimeExport.BufferSize = 2_000_000; // Very large buffer
      options.Performance.MaxParallelExports = 10;
      options.Performance.QueryBatchSize = 100_000; // Large batch size

      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert - Should have warnings about memory usage
      var warnings = result.Errors.Where(e => e.Severity == Severity.Warning);
      Assert.True(warnings.Any(), "Expected warnings about high memory usage");
    }

    [Fact]
    public void ConfigurationWithMismatchedFeatureEnablement_FailsValidation()
    {
      // Arrange
      var options = CreateValidConfiguration();
      options.EnableAggregateExport = false; // Disable aggregate export
      
      // But schedule includes aggregates
      options.Schedules[0].IncludeAggregates = true;

      var validator = _serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.False(result.IsValid);
      Assert.Contains(result.Errors, e => e.ErrorMessage.Contains("Schedule export types must align with enabled features"));
    }

    [Fact]
    public void RealTimeExportConfiguration_ValidatesCorrectly()
    {
      // Arrange
      var options = new RealTimeExportOptions
      {
        BufferSize = 50000,
        BatchSize = 2500,
        FlushInterval = TimeSpan.FromSeconds(30),
        MaxBatchAge = TimeSpan.FromMinutes(1),
        OptimalFileSize = 25 * 1024 * 1024,
        MaxConcurrentWrites = 3,
        BackpressureThresholdPercent = 80,
        BackpressureCooldownPeriod = TimeSpan.FromMinutes(1)
      };

      var validator = _serviceProvider.GetRequiredService<IValidator<RealTimeExportOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.True(result.IsValid, $"Validation failed: {string.Join("; ", result.Errors.Select(e => e.ErrorMessage))}");
    }

    [Fact]
    public void PerformanceConfiguration_WithCircuitBreakerSettings_ValidatesCorrectly()
    {
      // Arrange
      var options = new PerformanceOptions
      {
        MaxParallelExports = 4,
        QueryBatchSize = 5000,
        EnableCircuitBreaker = true,
        CircuitBreaker = new CircuitBreakerOptions
        {
          FailureThreshold = 10,
          TimeoutDuration = TimeSpan.FromMinutes(2),
          ResetTimeout = TimeSpan.FromMinutes(10),
          SamplingDuration = TimeSpan.FromMinutes(5)
        }
      };

      var validator = _serviceProvider.GetRequiredService<IValidator<PerformanceOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.True(result.IsValid, $"Validation failed: {string.Join("; ", result.Errors.Select(e => e.ErrorMessage))}");
    }

    [Fact]
    public void EventFilterConfiguration_WithValidPatterns_ValidatesCorrectly()
    {
      // Arrange
      var options = new EventFilterConfiguration
      {
        IncludeEventTypes = { "Order*", "Customer*" },
        ExcludeEventTypes = { "*Internal*", "*Debug*" },
        StartDate = DateTime.UtcNow.AddDays(-30),
        EndDate = DateTime.UtcNow,
        MinimumVersion = 1,
        MaximumVersion = 10
      };

      var validator = _serviceProvider.GetRequiredService<IValidator<EventFilterConfiguration>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.True(result.IsValid, $"Validation failed: {string.Join("; ", result.Errors.Select(e => e.ErrorMessage))}");
    }

    [Fact]
    public void S3StorageConfiguration_WithValidSettings_ValidatesCorrectly()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        BucketName = "my-analytics-bucket",
        Region = "us-west-2",
        Prefix = "analytics-data/",
        MaxRetryAttempts = 3,
        RetryDelay = TimeSpan.FromSeconds(2),
        Timeout = TimeSpan.FromMinutes(10),
        MaxConcurrentUploads = 5,
        EnableMultipartUpload = true,
        PartSize = 10 * 1024 * 1024
      };

      var validator = _serviceProvider.GetRequiredService<IValidator<StorageOptions>>();

      // Act
      var result = validator.Validate(options);

      // Assert
      Assert.True(result.IsValid, $"Validation failed: {string.Join("; ", result.Errors.Select(e => e.ErrorMessage))}");
    }

    private static AnalyticsOptions CreateValidConfiguration()
    {
      return new AnalyticsOptions
      {
        Storage = new StorageOptions
        {
          Provider = StorageProvider.Local,
          LocalPath = "./test-exports",
          MaxRetryAttempts = 3,
          RetryDelay = TimeSpan.FromSeconds(1),
          Timeout = TimeSpan.FromMinutes(5)
        },
        Schedules = new List<ExportSchedule>
        {
          new()
          {
            Name = "test-schedule",
            Type = ExportType.Incremental,
            Interval = TimeSpan.FromMinutes(15),
            LookbackWindow = TimeSpan.FromMinutes(30),
            IncludeEventStreams = true,
            IncludeAggregates = true
          }
        },
        EnableRealTimeExport = true,
        RealTimeExport = new RealTimeExportOptions
        {
          BufferSize = 10000,
          BatchSize = 1000,
          FlushInterval = TimeSpan.FromMinutes(1),
          MaxBatchAge = TimeSpan.FromMinutes(2),
          OptimalFileSize = 50 * 1024 * 1024,
          MaxConcurrentWrites = 3
        },
        Performance = new PerformanceOptions
        {
          MaxParallelExports = 3,
          QueryBatchSize = 10000,
          EnableCircuitBreaker = true,
          EnableBackpressure = true
        },
        EnableEventStreamExport = true,
        EnableAggregateExport = true,
        EnableTimeSeriesExport = true
      };
    }
  }
}