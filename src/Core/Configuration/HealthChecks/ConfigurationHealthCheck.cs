using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using FluentValidation;
using Critter.Analytics.Core.Configuration.Validation;

namespace Critter.Analytics.Core.Configuration.HealthChecks
{
  /// <summary>
  /// Health check for validating analytics configuration
  /// </summary>
  public class ConfigurationHealthCheck : IHealthCheck
  {
    private readonly IOptionsMonitor<AnalyticsOptions> _optionsMonitor;
    private readonly IValidator<AnalyticsOptions> _validator;
    private readonly ILogger<ConfigurationHealthCheck> _logger;

    public ConfigurationHealthCheck(
      IOptionsMonitor<AnalyticsOptions> optionsMonitor,
      IValidator<AnalyticsOptions> validator,
      ILogger<ConfigurationHealthCheck> logger)
    {
      _optionsMonitor = optionsMonitor;
      _validator = validator;
      _logger = logger;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
      HealthCheckContext context,
      CancellationToken cancellationToken = default)
    {
      try
      {
        var options = _optionsMonitor.CurrentValue;
        var data = new Dictionary<string, object>();

        // Validate configuration
        var validationResult = await _validator.ValidateAsync(options, cancellationToken);

        // Collect basic configuration info
        data["StorageProvider"] = options.Storage.Provider.ToString();
        data["ScheduleCount"] = options.Schedules.Count;
        data["RealTimeExportEnabled"] = options.EnableRealTimeExport;
        data["EventStreamExportEnabled"] = options.EnableEventStreamExport;
        data["AggregateExportEnabled"] = options.EnableAggregateExport;
        data["TimeSeriesExportEnabled"] = options.EnableTimeSeriesExport;

        // Performance settings
        data["MaxParallelExports"] = options.Performance.MaxParallelExports;
        data["QueryBatchSize"] = options.Performance.QueryBatchSize;
        data["CircuitBreakerEnabled"] = options.Performance.EnableCircuitBreaker;
        data["BackpressureEnabled"] = options.Performance.EnableBackpressure;

        // Real-time export settings
        if (options.EnableRealTimeExport)
        {
          data["BufferSize"] = options.RealTimeExport.BufferSize;
          data["BatchSize"] = options.RealTimeExport.BatchSize;
          data["FlushInterval"] = options.RealTimeExport.FlushInterval.ToString();
          data["MaxConcurrentWrites"] = options.RealTimeExport.MaxConcurrentWrites;
        }

        // Storage settings
        if (options.Storage.Provider != StorageProvider.Local)
        {
          data["MaxRetryAttempts"] = options.Storage.MaxRetryAttempts;
          data["RetryDelay"] = options.Storage.RetryDelay.ToString();
          data["Timeout"] = options.Storage.Timeout.ToString();
          data["MaxConcurrentUploads"] = options.Storage.MaxConcurrentUploads;
        }

        // Check validation results
        if (validationResult.IsValid)
        {
          _logger.LogDebug("Analytics configuration validation passed");
          return HealthCheckResult.Healthy("Analytics configuration is valid", data);
        }

        // Handle validation errors
        var errors = validationResult.Errors.Select(e => e.ErrorMessage).ToArray();
        var warnings = validationResult.Errors
          .Where(e => e.Severity == Severity.Warning)
          .Select(e => e.ErrorMessage)
          .ToArray();
        var criticalErrors = validationResult.Errors
          .Where(e => e.Severity == Severity.Error)
          .Select(e => e.ErrorMessage)
          .ToArray();

        data["ValidationErrors"] = errors;
        data["ValidationWarnings"] = warnings;
        data["CriticalErrors"] = criticalErrors;

        if (criticalErrors.Any())
        {
          _logger.LogError("Analytics configuration has critical validation errors: {Errors}", 
            string.Join("; ", criticalErrors));
          return HealthCheckResult.Unhealthy(
            $"Analytics configuration has {criticalErrors.Length} critical validation errors",
            data: data);
        }

        if (warnings.Any())
        {
          _logger.LogWarning("Analytics configuration has validation warnings: {Warnings}", 
            string.Join("; ", warnings));
          return HealthCheckResult.Degraded(
            $"Analytics configuration has {warnings.Length} validation warnings",
            data: data);
        }

        return HealthCheckResult.Healthy("Analytics configuration is valid", data);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to check analytics configuration health");
        return HealthCheckResult.Unhealthy(
          "Failed to validate analytics configuration",
          exception: ex);
      }
    }
  }
}