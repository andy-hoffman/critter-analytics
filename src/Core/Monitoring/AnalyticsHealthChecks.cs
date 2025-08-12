using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Health check for the analytics event buffer
/// </summary>
public class BufferHealthCheck : IHealthCheck
{
  private readonly IEventBuffer _eventBuffer;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<BufferHealthCheck> _logger;

  public BufferHealthCheck(
    IEventBuffer eventBuffer,
    IOptions<AnalyticsOptions> options,
    ILogger<BufferHealthCheck> logger)
  {
    _eventBuffer = eventBuffer ?? throw new ArgumentNullException(nameof(eventBuffer));
    _options = options.Value ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  public Task<HealthCheckResult> CheckHealthAsync(
    HealthCheckContext context,
    CancellationToken cancellationToken = default)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      var data = new Dictionary<string, object>();
      
      // Check buffer capacity and utilization
      var bufferCount = _eventBuffer.Count;
      var bufferCapacity = _eventBuffer.Capacity;
      var utilizationPercentage = bufferCapacity > 0 ? (double)bufferCount / bufferCapacity * 100 : 0;
      
      data["buffer_count"] = bufferCount;
      data["buffer_capacity"] = bufferCapacity;
      data["utilization_percentage"] = Math.Round(utilizationPercentage, 2);
      
      // Determine health status based on utilization
      var status = utilizationPercentage switch
      {
        >= 95 => HealthStatus.Unhealthy,
        >= 80 => HealthStatus.Degraded,
        _ => HealthStatus.Healthy
      };
      
      var message = status switch
      {
        HealthStatus.Unhealthy => $"Buffer critically full: {utilizationPercentage:F1}% utilization",
        HealthStatus.Degraded => $"Buffer highly utilized: {utilizationPercentage:F1}% utilization",
        _ => $"Buffer healthy: {utilizationPercentage:F1}% utilization"
      };
      
      stopwatch.Stop();
      data["check_duration_ms"] = stopwatch.ElapsedMilliseconds;
      
      _logger.LogDebug("Buffer health check completed: {Status} - {Message}", status, message);
      
      return Task.FromResult(new HealthCheckResult(status, message, data: data));
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Buffer health check failed after {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);
      
      return Task.FromResult(new HealthCheckResult(
        HealthStatus.Unhealthy,
        "Buffer health check failed",
        ex,
        new Dictionary<string, object>
        {
          ["check_duration_ms"] = stopwatch.ElapsedMilliseconds,
          ["error_type"] = ex.GetType().Name
        }));
    }
  }
}

/// <summary>
/// Health check for storage provider connectivity
/// </summary>
public class StorageHealthCheck : IHealthCheck
{
  private readonly IStorageProvider _storageProvider;
  private readonly ILogger<StorageHealthCheck> _logger;

  public StorageHealthCheck(
    IStorageProvider storageProvider,
    ILogger<StorageHealthCheck> logger)
  {
    _storageProvider = storageProvider ?? throw new ArgumentNullException(nameof(storageProvider));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  public async Task<HealthCheckResult> CheckHealthAsync(
    HealthCheckContext context,
    CancellationToken cancellationToken = default)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      // Add a timeout to prevent hanging
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
      cts.CancelAfter(TimeSpan.FromSeconds(10)); // 10 second timeout for health check
      
      var data = new Dictionary<string, object>();
      
      // Test basic connectivity by attempting to write and read a test file
      var testKey = $"health-check-{Guid.NewGuid():N}";
      var testContent = "health-check-test";
      
      using var testStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(testContent));
      
      // Test write operation
      var writeStopwatch = Stopwatch.StartNew();
      var storageKey = await _storageProvider.WriteAsync(testStream, testKey);
      writeStopwatch.Stop();
      
      data["write_duration_ms"] = writeStopwatch.ElapsedMilliseconds;
      data["storage_key"] = storageKey;
      
      // Test read operation
      var readStopwatch = Stopwatch.StartNew();
      using var readStream = await _storageProvider.ReadAsync(storageKey);
      readStopwatch.Stop();
      
      data["read_duration_ms"] = readStopwatch.ElapsedMilliseconds;
      
      // Verify content
      using var reader = new StreamReader(readStream);
      var readContent = await reader.ReadToEndAsync(cts.Token);
      var contentMatches = readContent == testContent;
      
      data["content_verification"] = contentMatches;
      
      // Clean up test file
      try
      {
        await _storageProvider.DeleteAsync(storageKey);
      }
      catch (Exception cleanupEx)
      {
        _logger.LogWarning(cleanupEx, "Failed to clean up health check test file: {StorageKey}", storageKey);
        data["cleanup_warning"] = "Failed to delete test file";
      }
      
      stopwatch.Stop();
      data["total_duration_ms"] = stopwatch.ElapsedMilliseconds;
      
      var status = contentMatches ? HealthStatus.Healthy : HealthStatus.Degraded;
      var message = contentMatches 
        ? $"Storage healthy: write/read test completed in {stopwatch.ElapsedMilliseconds}ms"
        : "Storage degraded: content verification failed";
      
      _logger.LogDebug("Storage health check completed: {Status} - {Message}", status, message);
      
      return new HealthCheckResult(status, message, data: data);
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Storage health check failed after {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);
      
      return new HealthCheckResult(
        HealthStatus.Unhealthy,
        "Storage provider is not accessible",
        ex,
        new Dictionary<string, object>
        {
          ["total_duration_ms"] = stopwatch.ElapsedMilliseconds,
          ["error_type"] = ex.GetType().Name,
          ["error_message"] = ex.Message
        });
    }
  }
}

/// <summary>
/// Health check for export operations status
/// </summary>
public class ExportHealthCheck : IHealthCheck
{
  private readonly IExportStateTracker _stateTracker;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<ExportHealthCheck> _logger;

  public ExportHealthCheck(
    IExportStateTracker stateTracker,
    IOptions<AnalyticsOptions> options,
    ILogger<ExportHealthCheck> logger)
  {
    _stateTracker = stateTracker ?? throw new ArgumentNullException(nameof(stateTracker));
    _options = options.Value ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  public async Task<HealthCheckResult> CheckHealthAsync(
    HealthCheckContext context,
    CancellationToken cancellationToken = default)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      var data = new Dictionary<string, object>();
      var issues = new List<string>();
      var now = DateTimeOffset.UtcNow;
      
      // Check the status of configured schedules
      foreach (var schedule in _options.Schedules)
      {
        var checkpoint = await _stateTracker.GetLastCheckpoint(schedule.Name);
        
        if (checkpoint == null)
        {
          issues.Add($"Schedule '{schedule.Name}' has never run");
          data[$"schedule_{schedule.Name}_status"] = "never_run";
          continue;
        }
        
        var timeSinceLastExport = now - checkpoint.Timestamp;
        var expectedInterval = schedule.Interval ?? TimeSpan.FromDays(1); // Default to daily if not specified
        var overdueThreshold = expectedInterval.Add(expectedInterval); // 2x the expected interval
        
        data[$"schedule_{schedule.Name}_last_export"] = checkpoint.Timestamp.ToString("O");
        data[$"schedule_{schedule.Name}_minutes_ago"] = Math.Round(timeSinceLastExport.TotalMinutes, 2);
        data[$"schedule_{schedule.Name}_expected_interval_minutes"] = expectedInterval.TotalMinutes;
        
        if (timeSinceLastExport > overdueThreshold)
        {
          issues.Add($"Schedule '{schedule.Name}' is {timeSinceLastExport.TotalHours:F1} hours overdue");
          data[$"schedule_{schedule.Name}_status"] = "overdue";
        }
        else
        {
          data[$"schedule_{schedule.Name}_status"] = "healthy";
        }
      }
      
      // Overall status determination
      var status = issues.Count switch
      {
        0 => HealthStatus.Healthy,
        var count when count <= _options.Schedules.Count / 2 => HealthStatus.Degraded,
        _ => HealthStatus.Unhealthy
      };
      
      var message = status switch
      {
        HealthStatus.Healthy => $"All {_options.Schedules.Count} export schedules are healthy",
        HealthStatus.Degraded => $"{issues.Count} of {_options.Schedules.Count} export schedules have issues",
        _ => $"Multiple export schedules are failing: {string.Join("; ", issues)}"
      };
      
      stopwatch.Stop();
      data["total_schedules"] = _options.Schedules.Count;
      data["issues_count"] = issues.Count;
      data["check_duration_ms"] = stopwatch.ElapsedMilliseconds;
      
      if (issues.Any())
      {
        data["issues"] = issues.ToArray();
      }
      
      _logger.LogDebug("Export health check completed: {Status} - {Message}", status, message);
      
      return new HealthCheckResult(status, message, data: data);
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Export health check failed after {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);
      
      return new HealthCheckResult(
        HealthStatus.Unhealthy,
        "Export health check failed",
        ex,
        new Dictionary<string, object>
        {
          ["check_duration_ms"] = stopwatch.ElapsedMilliseconds,
          ["error_type"] = ex.GetType().Name
        });
    }
  }
}

/// <summary>
/// Composite health check that provides an overall analytics system health status
/// </summary>
public class AnalyticsSystemHealthCheck : IHealthCheck
{
  private readonly IServiceProvider _serviceProvider;
  private readonly ILogger<AnalyticsSystemHealthCheck> _logger;

  public AnalyticsSystemHealthCheck(
    IServiceProvider serviceProvider,
    ILogger<AnalyticsSystemHealthCheck> logger)
  {
    _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  public async Task<HealthCheckResult> CheckHealthAsync(
    HealthCheckContext context,
    CancellationToken cancellationToken = default)
  {
    var stopwatch = Stopwatch.StartNew();
    var data = new Dictionary<string, object>();
    var componentResults = new Dictionary<string, HealthCheckResult>();
    
    try
    {
      // Run all component health checks
      var healthChecks = new Dictionary<string, Func<Task<HealthCheckResult>>>
      {
        ["buffer"] = () => _serviceProvider.GetRequiredService<BufferHealthCheck>()
                         .CheckHealthAsync(context, cancellationToken),
        ["storage"] = () => _serviceProvider.GetRequiredService<StorageHealthCheck>()
                          .CheckHealthAsync(context, cancellationToken),
        ["exports"] = () => _serviceProvider.GetRequiredService<ExportHealthCheck>()
                          .CheckHealthAsync(context, cancellationToken)
      };
      
      // Execute all health checks in parallel
      var tasks = healthChecks.Select(async kvp =>
      {
        try
        {
          var result = await kvp.Value();
          componentResults[kvp.Key] = result;
          data[$"{kvp.Key}_status"] = result.Status.ToString();
          data[$"{kvp.Key}_description"] = result.Description ?? "";
        }
        catch (Exception ex)
        {
          var failedResult = new HealthCheckResult(HealthStatus.Unhealthy, $"Health check failed: {ex.Message}", ex);
          componentResults[kvp.Key] = failedResult;
          data[$"{kvp.Key}_status"] = "Failed";
          data[$"{kvp.Key}_error"] = ex.Message;
        }
      });
      
      await Task.WhenAll(tasks);
      
      // Determine overall status
      var healthyCount = componentResults.Values.Count(r => r.Status == HealthStatus.Healthy);
      var degradedCount = componentResults.Values.Count(r => r.Status == HealthStatus.Degraded);
      var unhealthyCount = componentResults.Values.Count(r => r.Status == HealthStatus.Unhealthy);
      
      var overallStatus = (unhealthyCount, degradedCount) switch
      {
        (0, 0) => HealthStatus.Healthy,
        (0, _) => HealthStatus.Degraded,
        _ => HealthStatus.Unhealthy
      };
      
      var message = overallStatus switch
      {
        HealthStatus.Healthy => "All analytics components are healthy",
        HealthStatus.Degraded => $"{degradedCount} components degraded, {healthyCount} healthy",
        _ => $"{unhealthyCount} components unhealthy, {degradedCount} degraded, {healthyCount} healthy"
      };
      
      stopwatch.Stop();
      data["total_components"] = componentResults.Count;
      data["healthy_components"] = healthyCount;
      data["degraded_components"] = degradedCount;
      data["unhealthy_components"] = unhealthyCount;
      data["check_duration_ms"] = stopwatch.ElapsedMilliseconds;
      
      _logger.LogInformation("Analytics system health check completed: {Status} - {Message}", overallStatus, message);
      
      return new HealthCheckResult(overallStatus, message, data: data);
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Analytics system health check failed after {ElapsedMs}ms", stopwatch.ElapsedMilliseconds);
      
      return new HealthCheckResult(
        HealthStatus.Unhealthy,
        "System health check failed",
        ex,
        new Dictionary<string, object>
        {
          ["check_duration_ms"] = stopwatch.ElapsedMilliseconds,
          ["error_type"] = ex.GetType().Name
        });
    }
  }
}