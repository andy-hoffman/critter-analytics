using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Tracking;

namespace Critter.Analytics.Core.Configuration.HealthChecks
{
  /// <summary>
  /// Enhanced health check for comprehensive analytics system monitoring
  /// </summary>
  public class EnhancedAnalyticsHealthCheck : IHealthCheck
  {
    private readonly IStorageProvider _storageProvider;
    private readonly IEventBuffer _eventBuffer;
    private readonly IExportStateTracker _stateTracker;
    private readonly IOptions<AnalyticsOptions> _options;
    private readonly ILogger<EnhancedAnalyticsHealthCheck> _logger;
    
    // Thresholds for health status
    private const double MemoryWarningThresholdPercent = 80;
    private const double MemoryCriticalThresholdPercent = 90;
    private const double BufferWarningThresholdPercent = 75;
    private const double BufferCriticalThresholdPercent = 90;
    private const int MaxExportDelayMinutes = 60;
    private const int MaxExportDelayWarningMinutes = 30;

    public EnhancedAnalyticsHealthCheck(
      IStorageProvider storageProvider,
      IEventBuffer eventBuffer,
      IExportStateTracker stateTracker,
      IOptions<AnalyticsOptions> options,
      ILogger<EnhancedAnalyticsHealthCheck> logger)
    {
      _storageProvider = storageProvider;
      _eventBuffer = eventBuffer;
      _stateTracker = stateTracker;
      _options = options;
      _logger = logger;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
      HealthCheckContext context,
      CancellationToken cancellationToken)
    {
      try
      {
        var stopwatch = Stopwatch.StartNew();
        
        // Run all checks in parallel
        var checks = new Dictionary<string, Task<ComponentHealthResult>>
        {
          ["storage"] = CheckStorageHealthAsync(cancellationToken),
          ["buffer"] = CheckBufferHealthAsync(cancellationToken),
          ["exports"] = CheckExportHealthAsync(cancellationToken),
          ["memory"] = CheckMemoryHealthAsync(cancellationToken)
        };
        
        var results = await Task.WhenAll(checks.Values);
        stopwatch.Stop();
        
        // Build health data
        var healthData = new Dictionary<string, object>
        {
          ["check_duration_ms"] = stopwatch.ElapsedMilliseconds,
          ["timestamp"] = DateTime.UtcNow.ToString("O")
        };
        
        // Add individual check results to data
        var checkResults = checks.Keys.Zip(results, (key, result) => new { key, result }).ToList();
        foreach (var check in checkResults)
        {
          healthData[$"{check.key}.status"] = check.result.Status.ToString();
          healthData[$"{check.key}.message"] = check.result.Message;
          
          foreach (var metric in check.result.Metrics)
          {
            healthData[$"{check.key}.{metric.Key}"] = metric.Value;
          }
        }
        
        // Determine overall health status
        var criticalCount = results.Count(r => r.Status == HealthStatus.Unhealthy);
        var warningCount = results.Count(r => r.Status == HealthStatus.Degraded);
        var healthyCount = results.Count(r => r.Status == HealthStatus.Healthy);
        
        if (criticalCount > 0)
        {
          var failedChecks = checkResults
            .Where(c => c.result.Status == HealthStatus.Unhealthy)
            .Select(c => c.key);
          
          return HealthCheckResult.Unhealthy(
            $"Critical failures detected in: {string.Join(", ", failedChecks)}",
            null,
            healthData);
        }
        
        if (warningCount > 0)
        {
          var degradedChecks = checkResults
            .Where(c => c.result.Status == HealthStatus.Degraded)
            .Select(c => c.key);
          
          return HealthCheckResult.Degraded(
            $"Degraded performance in: {string.Join(", ", degradedChecks)}",
            null,
            healthData);
        }
        
        return HealthCheckResult.Healthy(
          $"All systems operational ({healthyCount} checks passed)",
          healthData);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Health check failed with exception");
        return HealthCheckResult.Unhealthy(
          "Health check failed with exception",
          ex,
          new Dictionary<string, object>
          {
            ["error"] = ex.Message,
            ["type"] = ex.GetType().Name
          });
      }
    }

    private async Task<ComponentHealthResult> CheckStorageHealthAsync(CancellationToken cancellationToken)
    {
      try
      {
        var stopwatch = Stopwatch.StartNew();
        var isHealthy = await _storageProvider.CheckHealthAsync();
        stopwatch.Stop();
        
        var metrics = new Dictionary<string, object>
        {
          ["response_time_ms"] = stopwatch.ElapsedMilliseconds,
          ["provider_type"] = _options.Value.Storage.Provider.ToString()
        };
        
        if (!isHealthy)
        {
          return new ComponentHealthResult
          {
            Status = HealthStatus.Unhealthy,
            Message = "Storage provider is not accessible",
            Metrics = metrics
          };
        }
        
        if (stopwatch.ElapsedMilliseconds > 5000)
        {
          return new ComponentHealthResult
          {
            Status = HealthStatus.Degraded,
            Message = $"Storage provider is slow (response time: {stopwatch.ElapsedMilliseconds}ms)",
            Metrics = metrics
          };
        }
        
        return new ComponentHealthResult
        {
          Status = HealthStatus.Healthy,
          Message = "Storage provider is healthy",
          Metrics = metrics
        };
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Storage health check failed");
        return new ComponentHealthResult
        {
          Status = HealthStatus.Unhealthy,
          Message = $"Storage health check failed: {ex.Message}",
          Metrics = new Dictionary<string, object> { ["error"] = ex.GetType().Name }
        };
      }
    }

    private Task<ComponentHealthResult> CheckBufferHealthAsync(CancellationToken cancellationToken)
    {
      try
      {
        var bufferCount = _eventBuffer.Count;
        var bufferCapacity = _eventBuffer.Capacity;
        var utilizationPercent = bufferCapacity > 0 ? (double)bufferCount / bufferCapacity * 100 : 0;
        
        var metrics = new Dictionary<string, object>
        {
          ["count"] = bufferCount,
          ["capacity"] = bufferCapacity,
          ["utilization_percent"] = Math.Round(utilizationPercent, 2)
        };
        
        HealthStatus status;
        string message;
        
        if (utilizationPercent >= BufferCriticalThresholdPercent)
        {
          status = HealthStatus.Unhealthy;
          message = $"Buffer critically full ({utilizationPercent:F1}%), events may be dropped";
        }
        else if (utilizationPercent >= BufferWarningThresholdPercent)
        {
          status = HealthStatus.Degraded;
          message = $"Buffer utilization high ({utilizationPercent:F1}%)";
        }
        else
        {
          status = HealthStatus.Healthy;
          message = $"Buffer healthy ({utilizationPercent:F1}% utilized)";
        }
        
        return Task.FromResult(new ComponentHealthResult
        {
          Status = status,
          Message = message,
          Metrics = metrics
        });
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Buffer health check failed");
        return Task.FromResult(new ComponentHealthResult
        {
          Status = HealthStatus.Unhealthy,
          Message = $"Buffer health check failed: {ex.Message}",
          Metrics = new Dictionary<string, object> { ["error"] = ex.GetType().Name }
        });
      }
    }

    private async Task<ComponentHealthResult> CheckExportHealthAsync(CancellationToken cancellationToken)
    {
      try
      {
        var metrics = new Dictionary<string, object>();
        var worstStatus = HealthStatus.Healthy;
        var messages = new List<string>();
        
        // Check each configured schedule
        foreach (var schedule in _options.Value.Schedules)
        {
          var checkpoint = await _stateTracker.GetLastCheckpoint(schedule.Name);
          
          if (checkpoint == null)
          {
            metrics[$"schedule.{schedule.Name}.last_export"] = "never";
            metrics[$"schedule.{schedule.Name}.status"] = "no_data";
            continue;
          }
          
          var timeSinceLastExport = DateTimeOffset.UtcNow - checkpoint.Timestamp;
          var minutesSinceExport = (int)timeSinceLastExport.TotalMinutes;
          
          metrics[$"schedule.{schedule.Name}.last_export"] = checkpoint.Timestamp.ToString("O");
          metrics[$"schedule.{schedule.Name}.minutes_since_export"] = minutesSinceExport;
          metrics[$"schedule.{schedule.Name}.last_record_count"] = checkpoint.RecordCounts?.Values.Sum() ?? 0;
          
          // Check if export is overdue based on schedule interval
          var expectedInterval = schedule.Interval ?? TimeSpan.FromDays(1);
          var maxAcceptableDelay = expectedInterval.Add(TimeSpan.FromMinutes(MaxExportDelayMinutes));
          var warningDelay = expectedInterval.Add(TimeSpan.FromMinutes(MaxExportDelayWarningMinutes));
          
          if (timeSinceLastExport > maxAcceptableDelay)
          {
            worstStatus = HealthStatus.Unhealthy;
            messages.Add($"Schedule '{schedule.Name}' is critically overdue (last run: {minutesSinceExport} minutes ago)");
            metrics[$"schedule.{schedule.Name}.status"] = "critical";
          }
          else if (timeSinceLastExport > warningDelay)
          {
            if (worstStatus == HealthStatus.Healthy)
              worstStatus = HealthStatus.Degraded;
            messages.Add($"Schedule '{schedule.Name}' is overdue (last run: {minutesSinceExport} minutes ago)");
            metrics[$"schedule.{schedule.Name}.status"] = "warning";
          }
          else
          {
            metrics[$"schedule.{schedule.Name}.status"] = "healthy";
          }
        }
        
        string message = messages.Any() 
          ? string.Join("; ", messages)
          : "All export schedules are running on time";
        
        return new ComponentHealthResult
        {
          Status = worstStatus,
          Message = message,
          Metrics = metrics
        };
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Export health check failed");
        return new ComponentHealthResult
        {
          Status = HealthStatus.Unhealthy,
          Message = $"Export health check failed: {ex.Message}",
          Metrics = new Dictionary<string, object> { ["error"] = ex.GetType().Name }
        };
      }
    }

    private Task<ComponentHealthResult> CheckMemoryHealthAsync(CancellationToken cancellationToken)
    {
      try
      {
        // Get current process memory usage
        using var process = Process.GetCurrentProcess();
        var workingSetMb = process.WorkingSet64 / (1024 * 1024);
        var privateMemoryMb = process.PrivateMemorySize64 / (1024 * 1024);
        var virtualMemoryMb = process.VirtualMemorySize64 / (1024 * 1024);
        
        // Get GC memory info
        var totalMemory = GC.GetTotalMemory(false);
        var totalMemoryMb = totalMemory / (1024 * 1024);
        
        // Estimate memory load percentage based on working set vs a reasonable limit
        // Use 2GB as a reasonable threshold for analytics workload
        const long reasonableMemoryLimitMb = 2048;
        var memoryLoadPercent = (double)workingSetMb / reasonableMemoryLimitMb * 100;
        
        var metrics = new Dictionary<string, object>
        {
          ["working_set_mb"] = workingSetMb,
          ["private_memory_mb"] = privateMemoryMb,
          ["virtual_memory_mb"] = virtualMemoryMb,
          ["gc_heap_mb"] = totalMemoryMb,
          ["memory_load_percent"] = Math.Round(memoryLoadPercent, 2),
          ["gen0_collections"] = GC.CollectionCount(0),
          ["gen1_collections"] = GC.CollectionCount(1),
          ["gen2_collections"] = GC.CollectionCount(2)
        };
        
        HealthStatus status;
        string message;
        
        if (memoryLoadPercent >= MemoryCriticalThresholdPercent)
        {
          status = HealthStatus.Unhealthy;
          message = $"Memory usage critical ({memoryLoadPercent:F1}%), system may become unstable";
        }
        else if (memoryLoadPercent >= MemoryWarningThresholdPercent)
        {
          status = HealthStatus.Degraded;
          message = $"Memory usage high ({memoryLoadPercent:F1}%)";
        }
        else
        {
          status = HealthStatus.Healthy;
          message = $"Memory usage normal ({memoryLoadPercent:F1}%)";
        }
        
        return Task.FromResult(new ComponentHealthResult
        {
          Status = status,
          Message = message,
          Metrics = metrics
        });
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Memory health check failed");
        return Task.FromResult(new ComponentHealthResult
        {
          Status = HealthStatus.Unhealthy,
          Message = $"Memory health check failed: {ex.Message}",
          Metrics = new Dictionary<string, object> { ["error"] = ex.GetType().Name }
        });
      }
    }

    /// <summary>
    /// Result from individual component health check
    /// </summary>
    private class ComponentHealthResult
    {
      public HealthStatus Status { get; set; }
      public string Message { get; set; } = string.Empty;
      public Dictionary<string, object> Metrics { get; set; } = new();
    }
  }
}