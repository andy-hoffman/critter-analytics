using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using System.Diagnostics;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Comprehensive health check for analytics components
/// </summary>
public class AnalyticsHealthCheck : IHealthCheck
{
  private readonly AnalyticsOptions _options;
  private readonly IExportStateTracker? _stateTracker;
  private readonly IEventBuffer? _eventBuffer;
  private readonly IStorageProvider? _storageProvider;
  private readonly AnalyticsMetrics? _metrics;
  private readonly ILogger<AnalyticsHealthCheck> _logger;
  
  public AnalyticsHealthCheck(
    AnalyticsOptions options,
    ILogger<AnalyticsHealthCheck> logger,
    IExportStateTracker? stateTracker = null,
    IEventBuffer? eventBuffer = null,
    IStorageProvider? storageProvider = null,
    AnalyticsMetrics? metrics = null)
  {
    _options = options ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _stateTracker = stateTracker;
    _eventBuffer = eventBuffer;
    _storageProvider = storageProvider;
    _metrics = metrics;
  }
  
  public async Task<HealthCheckResult> CheckHealthAsync(
    HealthCheckContext context, 
    CancellationToken cancellationToken = default)
  {
    var stopwatch = Stopwatch.StartNew();
    var healthData = new Dictionary<string, object>();
    var issues = new List<string>();
    var warnings = new List<string>();
    
    try
    {
      // Check based on configured check level
      var checkLevel = GetCheckLevel(context);
      
      await CheckCoreComponents(healthData, issues, warnings, checkLevel, cancellationToken);
      await CheckExportScheduleHealth(healthData, issues, warnings, checkLevel, cancellationToken);
      await CheckBufferHealth(healthData, issues, warnings, checkLevel, cancellationToken);
      await CheckStorageHealth(healthData, issues, warnings, checkLevel, cancellationToken);
      
      stopwatch.Stop();
      
      // Record health check metrics
      var isHealthy = issues.Count == 0;
      _metrics?.RecordHealthCheck("analytics_overall", stopwatch.Elapsed, isHealthy);
      
      // Determine overall health status
      var status = DetermineHealthStatus(issues, warnings);
      var description = BuildHealthDescription(issues, warnings, stopwatch.Elapsed);
      
      healthData["check_duration_ms"] = stopwatch.ElapsedMilliseconds;
      healthData["timestamp"] = DateTimeOffset.UtcNow.ToString("O");
      healthData["check_level"] = checkLevel.ToString();
      
      if (issues.Any())
      {
        healthData["issues"] = issues.ToArray();
      }
      
      if (warnings.Any())
      {
        healthData["warnings"] = warnings.ToArray();
      }
      
      _logger.LogInformation(
        "Health check completed in {Duration}ms - Status: {Status}, Issues: {IssueCount}, Warnings: {WarningCount}",
        stopwatch.ElapsedMilliseconds, status, issues.Count, warnings.Count);
      
      return new HealthCheckResult(status, description, data: healthData);
    }
    catch (OperationCanceledException)
    {
      _logger.LogWarning("Health check cancelled due to timeout");
      _metrics?.RecordHealthCheck("analytics_overall", stopwatch.Elapsed, false);
      
      healthData["error"] = "Health check timed out";
      return HealthCheckResult.Unhealthy("Health check timed out", data: healthData);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Health check failed with exception");
      _metrics?.RecordHealthCheck("analytics_overall", stopwatch.Elapsed, false);
      
      healthData["error"] = ex.Message;
      healthData["exception_type"] = ex.GetType().Name;
      
      return HealthCheckResult.Unhealthy($"Health check failed: {ex.Message}", ex, healthData);
    }
  }
  
  private Task CheckCoreComponents(
    Dictionary<string, object> healthData,
    List<string> issues,
    List<string> warnings,
    HealthCheckLevel checkLevel,
    CancellationToken cancellationToken)
  {
    // Check if analytics is enabled
    healthData["analytics_enabled"] = _options.EnableRealTimeExport;
    
    if (!_options.EnableRealTimeExport && checkLevel >= HealthCheckLevel.Basic)
    {
      warnings.Add("Real-time export is disabled");
    }
    
    // Check configuration validity
    if (_options.Schedules == null || !_options.Schedules.Any())
    {
      if (checkLevel >= HealthCheckLevel.Basic)
      {
        warnings.Add("No export schedules configured");
      }
    }
    else
    {
      healthData["configured_schedules"] = _options.Schedules.Count;
      
      // Validate schedule configurations
      foreach (var schedule in _options.Schedules)
      {
        if (string.IsNullOrEmpty(schedule.Name))
        {
          issues.Add($"Schedule with empty name found");
        }
        
        if (schedule.Interval == null && schedule.DailyAt == null && 
            schedule.WeeklyOn == null && schedule.MonthlyOnDay == null)
        {
          issues.Add($"Schedule '{schedule.Name}' has no valid timing configuration");
        }
      }
    }
    
    // Check component availability
    healthData["state_tracker_available"] = _stateTracker != null;
    healthData["event_buffer_available"] = _eventBuffer != null;
    healthData["storage_provider_available"] = _storageProvider != null;
    healthData["metrics_available"] = _metrics != null;
    
    if (_stateTracker == null && checkLevel >= HealthCheckLevel.Detailed)
    {
      warnings.Add("Export state tracker not available");
    }
    
    if (_eventBuffer == null && _options.EnableRealTimeExport && checkLevel >= HealthCheckLevel.Basic)
    {
      issues.Add("Event buffer not available but real-time export is enabled");
    }
    
    if (_storageProvider == null && checkLevel >= HealthCheckLevel.Basic)
    {
      issues.Add("Storage provider not available");
    }
    
    return Task.CompletedTask;
  }
  
  private async Task CheckExportScheduleHealth(
    Dictionary<string, object> healthData,
    List<string> issues,
    List<string> warnings,
    HealthCheckLevel checkLevel,
    CancellationToken cancellationToken)
  {
    if (_stateTracker == null || checkLevel < HealthCheckLevel.Basic)
    {
      return;
    }
    
    var scheduleHealth = new Dictionary<string, object>();
    var now = DateTime.UtcNow;
    
    try
    {
      foreach (var schedule in _options.Schedules ?? Enumerable.Empty<ExportSchedule>())
      {
        var scheduleData = new Dictionary<string, object>();
        
        try
        {
          // Get last checkpoint for this schedule
          var checkpoint = await _stateTracker.GetLastCheckpoint(schedule.Name);
          
          if (checkpoint != null)
          {
            var timeSinceLastExport = now - checkpoint.Timestamp;
            scheduleData["last_export"] = checkpoint.Timestamp.ToString("O");
            scheduleData["minutes_since_last_export"] = timeSinceLastExport.TotalMinutes;
            scheduleData["last_record_count"] = checkpoint.RecordCounts?.Values.Sum() ?? 0;
            
            // Check if schedule is overdue
            var expectedInterval = GetScheduleInterval(schedule);
            if (expectedInterval.HasValue)
            {
              var overdueThreshold = expectedInterval.Value.Multiply(2); // 2x the normal interval
              
              if (timeSinceLastExport > overdueThreshold)
              {
                issues.Add($"Schedule '{schedule.Name}' is overdue by {timeSinceLastExport.TotalMinutes:F1} minutes");
                scheduleData["status"] = "overdue";
              }
              else if (timeSinceLastExport > expectedInterval.Value.Multiply(1.5))
              {
                warnings.Add($"Schedule '{schedule.Name}' is behind schedule by {(timeSinceLastExport - expectedInterval.Value).TotalMinutes:F1} minutes");
                scheduleData["status"] = "behind_schedule";
              }
              else
              {
                scheduleData["status"] = "healthy";
              }
              
              scheduleData["expected_interval_minutes"] = expectedInterval.Value.TotalMinutes;
            }
            else
            {
              scheduleData["status"] = "unknown_interval";
            }
          }
          else
          {
            scheduleData["status"] = "never_run";
            if (checkLevel >= HealthCheckLevel.Detailed)
            {
              warnings.Add($"Schedule '{schedule.Name}' has never been executed");
            }
          }
        }
        catch (Exception ex)
        {
          _logger.LogWarning(ex, "Failed to check health for schedule {ScheduleName}", schedule.Name);
          scheduleData["status"] = "check_failed";
          scheduleData["error"] = ex.Message;
          
          if (checkLevel >= HealthCheckLevel.Detailed)
          {
            warnings.Add($"Failed to check schedule '{schedule.Name}': {ex.Message}");
          }
        }
        
        scheduleHealth[schedule.Name] = scheduleData;
      }
      
      healthData["schedules"] = scheduleHealth;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to check export schedule health");
      healthData["schedule_health_error"] = ex.Message;
      
      if (checkLevel >= HealthCheckLevel.Basic)
      {
        warnings.Add($"Could not check export schedule health: {ex.Message}");
      }
    }
  }
  
  private Task CheckBufferHealth(
    Dictionary<string, object> healthData,
    List<string> issues,
    List<string> warnings,
    HealthCheckLevel checkLevel,
    CancellationToken cancellationToken)
  {
    if (_eventBuffer == null)
    {
      return Task.CompletedTask;
    }
    
    try
    {
      var bufferData = new Dictionary<string, object>
      {
        ["current_count"] = _eventBuffer.Count,
        ["capacity"] = _eventBuffer.Capacity,
        ["utilization_percent"] = (_eventBuffer.Count / (double)_eventBuffer.Capacity) * 100
      };
      
      if (_eventBuffer.Metrics != null)
      {
        var metrics = _eventBuffer.Metrics.GetSnapshot();
        bufferData["items_added"] = metrics.ItemsAdded;
        bufferData["items_dropped"] = metrics.ItemsDropped;
        bufferData["items_taken"] = metrics.ItemsTaken;
        bufferData["drop_rate_percent"] = metrics.DropRate;
        bufferData["peak_size"] = metrics.PeakSize;
        bufferData["average_wait_time_ms"] = metrics.AverageWaitTimeMs;
        
        // Check buffer health thresholds
        var utilization = (_eventBuffer.Count / (double)_eventBuffer.Capacity) * 100;
        
        if (utilization > 90)
        {
          issues.Add($"Buffer utilization critically high: {utilization:F1}%");
          bufferData["status"] = "critical";
        }
        else if (utilization > 75)
        {
          warnings.Add($"Buffer utilization high: {utilization:F1}%");
          bufferData["status"] = "warning";
        }
        else
        {
          bufferData["status"] = "healthy";
        }
        
        // Check drop rate
        if (metrics.DropRate > 10)
        {
          issues.Add($"High buffer drop rate: {metrics.DropRate:F2}%");
        }
        else if (metrics.DropRate > 5)
        {
          warnings.Add($"Elevated buffer drop rate: {metrics.DropRate:F2}%");
        }
      }
      
      healthData["buffer"] = bufferData;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to check buffer health");
      healthData["buffer_health_error"] = ex.Message;
      
      if (checkLevel >= HealthCheckLevel.Basic)
      {
        warnings.Add($"Could not check buffer health: {ex.Message}");
      }
    }
    
    return Task.CompletedTask;
  }
  
  private async Task CheckStorageHealth(
    Dictionary<string, object> healthData,
    List<string> issues,
    List<string> warnings,
    HealthCheckLevel checkLevel,
    CancellationToken cancellationToken)
  {
    if (_storageProvider == null || checkLevel < HealthCheckLevel.Basic)
    {
      return;
    }
    
    var storageData = new Dictionary<string, object>
    {
      ["provider_type"] = _storageProvider.GetType().Name
    };
    
    try
    {
      // Basic connectivity check with timeout
      using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
      cts.CancelAfter(TimeSpan.FromSeconds(10)); // 10 second timeout for storage check
      
      var stopwatch = Stopwatch.StartNew();
      
      // Perform storage health check (implementation specific)
      var isHealthy = await PerformStorageHealthCheck(cts.Token);
      
      stopwatch.Stop();
      
      storageData["connectivity_check_ms"] = stopwatch.ElapsedMilliseconds;
      storageData["healthy"] = isHealthy;
      
      if (!isHealthy)
      {
        issues.Add("Storage provider connectivity check failed");
        storageData["status"] = "unhealthy";
      }
      else
      {
        storageData["status"] = "healthy";
      }
      
      _metrics?.RecordHealthCheck("storage_connectivity", stopwatch.Elapsed, isHealthy);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
      throw; // Re-throw if it's the main cancellation token
    }
    catch (OperationCanceledException)
    {
      storageData["status"] = "timeout";
      issues.Add("Storage connectivity check timed out");
      _logger.LogWarning("Storage health check timed out");
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Storage health check failed");
      storageData["status"] = "error";
      storageData["error"] = ex.Message;
      issues.Add($"Storage health check failed: {ex.Message}");
    }
    
    healthData["storage"] = storageData;
  }
  
  private async Task<bool> PerformStorageHealthCheck(CancellationToken cancellationToken)
  {
    if (_storageProvider == null)
      return false;
    
    try
    {
      // Try to write and read a small test file
      var testData = "analytics-health-check";
      var testPath = $"health-check/{DateTimeOffset.UtcNow:yyyy/MM/dd}/test-{Guid.NewGuid():N}.txt";
      
      using var testStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(testData));
      
      // Write test file
      var writtenPath = await _storageProvider.WriteAsync(testStream, testPath, cancellationToken);
      
      // Verify it exists
      var exists = await _storageProvider.ExistsAsync(writtenPath, cancellationToken);
      
      if (exists)
      {
        // Clean up test file
        try
        {
          await _storageProvider.DeleteAsync(writtenPath, cancellationToken);
        }
        catch (Exception ex)
        {
          _logger.LogDebug(ex, "Failed to cleanup health check test file {Path}", writtenPath);
          // Don't fail health check for cleanup failure
        }
      }
      
      return exists;
    }
    catch (Exception ex)
    {
      _logger.LogDebug(ex, "Storage health check failed");
      return false;
    }
  }
  
  private static TimeSpan? GetScheduleInterval(ExportSchedule schedule)
  {
    if (schedule.Interval.HasValue)
      return schedule.Interval.Value;
    
    if (schedule.DailyAt.HasValue)
      return TimeSpan.FromDays(1);
    
    if (schedule.WeeklyOn.HasValue)
      return TimeSpan.FromDays(7);
    
    if (schedule.MonthlyOnDay.HasValue)
      return TimeSpan.FromDays(30); // Approximate
    
    return null;
  }
  
  private static HealthCheckLevel GetCheckLevel(HealthCheckContext context)
  {
    // Check for level in tags or use default
    if (context.Registration.Tags.Contains("detailed"))
      return HealthCheckLevel.Detailed;
    
    if (context.Registration.Tags.Contains("basic"))
      return HealthCheckLevel.Basic;
    
    return HealthCheckLevel.Basic; // Default level
  }
  
  private static HealthStatus DetermineHealthStatus(List<string> issues, List<string> warnings)
  {
    if (issues.Any())
      return HealthStatus.Unhealthy;
    
    if (warnings.Any())
      return HealthStatus.Degraded;
    
    return HealthStatus.Healthy;
  }
  
  private static string BuildHealthDescription(List<string> issues, List<string> warnings, TimeSpan duration)
  {
    if (issues.Any())
    {
      return $"Analytics unhealthy: {issues.Count} issue(s), {warnings.Count} warning(s) (checked in {duration.TotalMilliseconds:F0}ms)";
    }
    
    if (warnings.Any())
    {
      return $"Analytics degraded: {warnings.Count} warning(s) (checked in {duration.TotalMilliseconds:F0}ms)";
    }
    
    return $"Analytics healthy (checked in {duration.TotalMilliseconds:F0}ms)";
  }
}

/// <summary>
/// Health check detail levels
/// </summary>
public enum HealthCheckLevel
{
  /// <summary>
  /// Only critical checks
  /// </summary>
  Basic = 1,
  
  /// <summary>
  /// Detailed checks including performance metrics
  /// </summary>
  Detailed = 2
}