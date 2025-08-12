using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace Critter.Analytics.Core.Configuration.HealthChecks
{
  /// <summary>
  /// Health check for validating performance profile and resource utilization
  /// </summary>
  public class PerformanceProfileHealthCheck : IHealthCheck
  {
    private readonly IOptionsMonitor<AnalyticsOptions> _optionsMonitor;
    private readonly ILogger<PerformanceProfileHealthCheck> _logger;

    public PerformanceProfileHealthCheck(
      IOptionsMonitor<AnalyticsOptions> optionsMonitor,
      ILogger<PerformanceProfileHealthCheck> logger)
    {
      _optionsMonitor = optionsMonitor;
      _logger = logger;
    }

    public Task<HealthCheckResult> CheckHealthAsync(
      HealthCheckContext context,
      CancellationToken cancellationToken = default)
    {
      try
      {
        var options = _optionsMonitor.CurrentValue;
        var data = new Dictionary<string, object>();

        // System resource information
        var cpuCount = Environment.ProcessorCount;
        var totalMemory = GC.GetTotalMemory(false);
        var availableMemory = GetAvailablePhysicalMemory();

        data["CpuCores"] = cpuCount;
        data["CurrentMemoryUsage"] = totalMemory;
        data["AvailableMemory"] = availableMemory;

        // Performance configuration analysis
        var perfConfig = options.Performance;
        data["MaxParallelExports"] = perfConfig.MaxParallelExports;
        data["QueryBatchSize"] = perfConfig.QueryBatchSize;
        data["MaxMemoryUsageBytes"] = perfConfig.MaxMemoryUsageBytes;
        data["MaxDatabaseConnections"] = perfConfig.MaxDatabaseConnections;

        var issues = new List<string>();
        var warnings = new List<string>();

        // CPU utilization analysis
        var cpuUtilizationRatio = (double)perfConfig.MaxParallelExports / cpuCount;
        data["CpuUtilizationRatio"] = cpuUtilizationRatio;

        if (cpuUtilizationRatio > 2.0)
        {
          issues.Add($"Max parallel exports ({perfConfig.MaxParallelExports}) is more than 2x CPU cores ({cpuCount})");
        }
        else if (cpuUtilizationRatio > 1.5)
        {
          warnings.Add($"Max parallel exports ({perfConfig.MaxParallelExports}) may oversubscribe CPU cores ({cpuCount})");
        }

        // Memory analysis
        var estimatedMemoryUsage = EstimateMemoryUsage(options);
        data["EstimatedMemoryUsage"] = estimatedMemoryUsage;
        data["MemoryUtilizationPercent"] = (double)estimatedMemoryUsage / availableMemory * 100;

        if (estimatedMemoryUsage > perfConfig.MaxMemoryUsageBytes)
        {
          issues.Add($"Estimated memory usage ({FormatBytes(estimatedMemoryUsage)}) exceeds configured limit ({FormatBytes(perfConfig.MaxMemoryUsageBytes)})");
        }

        if (estimatedMemoryUsage > availableMemory * 0.8)
        {
          issues.Add($"Estimated memory usage ({FormatBytes(estimatedMemoryUsage)}) may exceed available memory ({FormatBytes(availableMemory)})");
        }
        else if (estimatedMemoryUsage > availableMemory * 0.6)
        {
          warnings.Add($"Estimated memory usage ({FormatBytes(estimatedMemoryUsage)}) is high relative to available memory");
        }

        // Database connection analysis
        if (perfConfig.MaxDatabaseConnections < perfConfig.MaxParallelExports)
        {
          issues.Add("Max database connections should be at least equal to max parallel exports");
        }

        // Real-time export analysis
        if (options.EnableRealTimeExport)
        {
          var realTimeConfig = options.RealTimeExport;
          var bufferMemoryUsage = EstimateBufferMemoryUsage(realTimeConfig);
          data["BufferMemoryUsage"] = bufferMemoryUsage;

          if (bufferMemoryUsage > perfConfig.MaxMemoryUsageBytes * 0.3)
          {
            warnings.Add($"Real-time buffer may use significant memory ({FormatBytes(bufferMemoryUsage)})");
          }

          // Write throughput analysis
          var writeUtilizationRatio = (double)realTimeConfig.MaxConcurrentWrites / cpuCount;
          data["WriteUtilizationRatio"] = writeUtilizationRatio;

          if (writeUtilizationRatio > 1.0)
          {
            warnings.Add($"Max concurrent writes ({realTimeConfig.MaxConcurrentWrites}) may exceed optimal CPU utilization");
          }
        }

        // Storage performance analysis
        var storageConfig = options.Storage;
        if (storageConfig.MaxConcurrentUploads > cpuCount * 2)
        {
          warnings.Add($"Max concurrent uploads ({storageConfig.MaxConcurrentUploads}) may be excessive for {cpuCount} CPU cores");
        }

        // Performance profile recommendations
        AnalyzePerformanceProfile(options, data, warnings);

        data["Issues"] = issues.ToArray();
        data["Warnings"] = warnings.ToArray();

        // Determine health status
        if (issues.Any())
        {
          _logger.LogError("Performance profile has issues: {Issues}", string.Join("; ", issues));
          return Task.FromResult(HealthCheckResult.Unhealthy(
            $"Performance profile has {issues.Count} issues",
            data: data));
        }

        if (warnings.Any())
        {
          _logger.LogWarning("Performance profile has warnings: {Warnings}", string.Join("; ", warnings));
          return Task.FromResult(HealthCheckResult.Degraded(
            $"Performance profile has {warnings.Count} warnings",
            data: data));
        }

        _logger.LogDebug("Performance profile health check passed");
        return Task.FromResult(HealthCheckResult.Healthy("Performance profile is optimal", data));
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Performance profile health check failed");
        return Task.FromResult(HealthCheckResult.Unhealthy(
          "Performance profile health check failed",
          exception: ex));
      }
    }

    private static long EstimateMemoryUsage(AnalyticsOptions options)
    {
      const int avgEventSize = 1024; // 1KB average event size
      const int avgAggregateSize = 4096; // 4KB average aggregate size

      long estimatedUsage = 0;

      // Query batch memory usage
      var queryMemory = options.Performance.MaxParallelExports * 
                       options.Performance.QueryBatchSize * 
                       avgAggregateSize;
      estimatedUsage += queryMemory;

      // Real-time buffer memory usage
      if (options.EnableRealTimeExport)
      {
        var bufferMemory = options.RealTimeExport.BufferSize * avgEventSize;
        estimatedUsage += bufferMemory;
      }

      // Add overhead (30%)
      estimatedUsage = (long)(estimatedUsage * 1.3);

      return estimatedUsage;
    }

    private static long EstimateBufferMemoryUsage(RealTimeExportOptions realTimeConfig)
    {
      const int avgEventSize = 1024; // 1KB average
      return realTimeConfig.BufferSize * avgEventSize;
    }

    private static long GetAvailablePhysicalMemory()
    {
      try
      {
        using var process = Process.GetCurrentProcess();
        // This is an approximation - in production you might use performance counters
        return process.WorkingSet64 * 4; // Rough estimate
      }
      catch
      {
        return 2L * 1024 * 1024 * 1024; // Default to 2GB if we can't determine
      }
    }

    private static string FormatBytes(long bytes)
    {
      string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
      int suffixIndex = 0;
      double size = bytes;

      while (size >= 1024 && suffixIndex < suffixes.Length - 1)
      {
        size /= 1024;
        suffixIndex++;
      }

      return $"{size:F2} {suffixes[suffixIndex]}";
    }

    private static void AnalyzePerformanceProfile(
      AnalyticsOptions options,
      Dictionary<string, object> data,
      List<string> warnings)
    {
      var cpuCount = Environment.ProcessorCount;

      // Development profile detection
      if (options.TestMode && options.Performance.MaxParallelExports == 1)
      {
        data["DetectedProfile"] = "Development/Testing";
        data["ProfileRecommendation"] = "Consider using staging or production profile for performance testing";
      }
      // High-performance profile detection
      else if (options.Performance.MaxParallelExports >= cpuCount && 
               options.RealTimeExport.BufferSize >= 50000)
      {
        data["DetectedProfile"] = "Production/High-Performance";
        if (cpuCount < 4)
        {
          warnings.Add("High-performance profile may not be suitable for systems with fewer than 4 CPU cores");
        }
      }
      // Conservative profile detection
      else if (options.Performance.MaxParallelExports <= cpuCount / 2)
      {
        data["DetectedProfile"] = "Conservative/Staging";
        data["ProfileRecommendation"] = "Consider increasing parallelism for better performance";
      }
      else
      {
        data["DetectedProfile"] = "Balanced";
      }

      // Workload analysis
      var scheduleCount = options.Schedules.Count;
      var hasFrequentSchedules = options.Schedules.Any(s => 
        s.Interval.HasValue && s.Interval.Value < TimeSpan.FromMinutes(10));

      if (hasFrequentSchedules && !options.Performance.EnableCircuitBreaker)
      {
        warnings.Add("Frequent scheduled exports without circuit breaker may cause cascade failures");
      }

      if (scheduleCount > 5 && options.Performance.MaxParallelExports < 3)
      {
        warnings.Add($"Many schedules ({scheduleCount}) with low parallelism may cause export delays");
      }
    }
  }
}