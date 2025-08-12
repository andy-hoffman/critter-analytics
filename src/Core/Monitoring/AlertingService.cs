using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Threshold-based alerting service with suppression and recovery notifications
/// </summary>
public class AlertingService : IDisposable
{
  private readonly AlertingOptions _options;
  private readonly AnalyticsMetrics _metrics;
  private readonly ILogger<AlertingService> _logger;
  private readonly HttpClient? _httpClient;
  private readonly ConcurrentDictionary<string, AlertState> _alertStates = new();
  private readonly Timer _evaluationTimer;
  private volatile bool _disposed;
  
  public AlertingService(
    IOptions<AlertingOptions> options,
    AnalyticsMetrics metrics,
    ILogger<AlertingService> logger,
    HttpClient? httpClient = null)
  {
    _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
    _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _httpClient = httpClient;
    
    // Start periodic evaluation
    _evaluationTimer = new Timer(EvaluateAlertsCallback, null, 
      _options.EvaluationInterval, _options.EvaluationInterval);
    
    _logger.LogInformation(
      "Alerting service initialized with {ThresholdCount} thresholds, evaluation interval: {EvaluationInterval}",
      _options.Thresholds.Count, _options.EvaluationInterval);
  }
  
  /// <summary>
  /// Manually trigger alert evaluation
  /// </summary>
  public async Task EvaluateAlertsAsync()
  {
    if (_disposed)
      return;
    
    try
    {
      var metricsSnapshot = _metrics.GetSnapshot();
      
      foreach (var threshold in _options.Thresholds)
      {
        await EvaluateThreshold(threshold, metricsSnapshot);
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to evaluate alerts");
    }
  }
  
  /// <summary>
  /// Manually fire an alert
  /// </summary>
  public async Task FireAlertAsync(string alertName, string message, AlertSeverity severity, Dictionary<string, object>? metadata = null)
  {
    if (_disposed)
      return;
    
    var alert = new Alert
    {
      Name = alertName,
      Message = message,
      Severity = severity,
      Timestamp = DateTimeOffset.UtcNow,
      Metadata = metadata ?? new Dictionary<string, object>()
    };
    
    await ProcessAlert(alert, isManual: true);
  }
  
  /// <summary>
  /// Get current alert states
  /// </summary>
  public IReadOnlyDictionary<string, AlertState> GetAlertStates()
  {
    if (_disposed)
      return new Dictionary<string, AlertState>();
    
    return new Dictionary<string, AlertState>(_alertStates);
  }
  
  /// <summary>
  /// Suppress an alert
  /// </summary>
  public void SuppressAlert(string alertName, TimeSpan? duration = null)
  {
    if (_disposed)
      return;
    
    if (_alertStates.TryGetValue(alertName, out var state))
    {
      var suppressUntil = duration.HasValue 
        ? DateTimeOffset.UtcNow.Add(duration.Value)
        : DateTimeOffset.MaxValue;
      
      state.SuppressedUntil = suppressUntil;
      state.LastUpdate = DateTimeOffset.UtcNow;
      
      _logger.LogInformation(
        "Alert {AlertName} suppressed until {SuppressUntil}",
        alertName, suppressUntil);
      
      _metrics.RecordAlert(alertName, state.CurrentSeverity.ToString(), "suppressed");
    }
  }
  
  /// <summary>
  /// Unsuppress an alert
  /// </summary>
  public void UnsuppressAlert(string alertName)
  {
    if (_disposed)
      return;
    
    if (_alertStates.TryGetValue(alertName, out var state))
    {
      state.SuppressedUntil = null;
      state.LastUpdate = DateTimeOffset.UtcNow;
      
      _logger.LogInformation("Alert {AlertName} unsuppressed", alertName);
    }
  }
  
  private void EvaluateAlertsCallback(object? state)
  {
    // Fire and forget with proper exception handling
    _ = EvaluateAlertsFromTimerAsync();
  }
  
  private async Task EvaluateAlertsFromTimerAsync()
  {
    try
    {
      await EvaluateAlertsAsync();
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Timer-triggered alert evaluation failed");
    }
  }
  
  private async Task EvaluateThreshold(AlertThreshold threshold, MetricsSnapshot metrics)
  {
    try
    {
      var currentValue = GetMetricValue(threshold.MetricName, metrics);
      if (!currentValue.HasValue)
      {
        _logger.LogDebug("Metric {MetricName} not available for threshold evaluation", threshold.MetricName);
        return;
      }
      
      var alertKey = threshold.Name;
      var alertState = _alertStates.GetOrAdd(alertKey, _ => new AlertState 
      { 
        AlertName = alertKey,
        ThresholdName = threshold.Name
      });
      
      // Check if alert is suppressed
      if (alertState.SuppressedUntil.HasValue && DateTimeOffset.UtcNow < alertState.SuppressedUntil.Value)
      {
        return; // Skip evaluation for suppressed alerts
      }
      
      // Evaluate threshold conditions
      var severity = EvaluateConditions(threshold, currentValue.Value);
      var wasActive = alertState.IsActive;
      var previousSeverity = alertState.CurrentSeverity;
      
      alertState.CurrentValue = currentValue.Value;
      alertState.LastEvaluation = DateTimeOffset.UtcNow;
      alertState.EvaluationCount++;
      
      if (severity.HasValue)
      {
        // Alert condition met
        alertState.IsActive = true;
        alertState.CurrentSeverity = severity.Value;
        alertState.LastTriggered = DateTimeOffset.UtcNow;
        
        if (!wasActive || previousSeverity != severity.Value)
        {
          // New alert or severity change
          var alert = CreateAlert(threshold, severity.Value, currentValue.Value);
          await ProcessAlert(alert);
          
          alertState.FireCount++;
          alertState.LastUpdate = DateTimeOffset.UtcNow;
        }
      }
      else if (wasActive)
      {
        // Alert condition no longer met - recovery
        alertState.IsActive = false;
        alertState.CurrentSeverity = AlertSeverity.Info;
        alertState.LastRecovered = DateTimeOffset.UtcNow;
        
        var recoveryAlert = CreateRecoveryAlert(threshold, currentValue.Value);
        await ProcessAlert(recoveryAlert);
        
        alertState.RecoveryCount++;
        alertState.LastUpdate = DateTimeOffset.UtcNow;
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to evaluate threshold {ThresholdName}", threshold.Name);
    }
  }
  
  private double? GetMetricValue(string metricName, MetricsSnapshot metrics)
  {
    return metricName.ToLower() switch
    {
      "buffer.utilization" => metrics.BufferUtilization,
      "buffer.throughput" => metrics.BufferThroughput,
      "exports.active" => metrics.ActiveExports,
      "export.last_timestamp_age_minutes" => metrics.LastExportTimestamp > 0 
        ? (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - metrics.LastExportTimestamp) / 60.0
        : null,
      _ => null
    };
  }
  
  private AlertSeverity? EvaluateConditions(AlertThreshold threshold, double value)
  {
    // Check critical first (highest severity)
    if (threshold.CriticalValue.HasValue && 
        EvaluateCondition(value, threshold.CriticalValue.Value, threshold.Operator))
    {
      return AlertSeverity.Critical;
    }
    
    // Check warning
    if (threshold.WarningValue.HasValue && 
        EvaluateCondition(value, threshold.WarningValue.Value, threshold.Operator))
    {
      return AlertSeverity.Warning;
    }
    
    return null; // No condition met
  }
  
  private static bool EvaluateCondition(double currentValue, double thresholdValue, ThresholdOperator op)
  {
    return op switch
    {
      ThresholdOperator.GreaterThan => currentValue > thresholdValue,
      ThresholdOperator.GreaterThanOrEqual => currentValue >= thresholdValue,
      ThresholdOperator.LessThan => currentValue < thresholdValue,
      ThresholdOperator.LessThanOrEqual => currentValue <= thresholdValue,
      ThresholdOperator.Equal => Math.Abs(currentValue - thresholdValue) < 0.001,
      ThresholdOperator.NotEqual => Math.Abs(currentValue - thresholdValue) >= 0.001,
      _ => false
    };
  }
  
  private Alert CreateAlert(AlertThreshold threshold, AlertSeverity severity, double currentValue)
  {
    var thresholdValue = severity == AlertSeverity.Critical 
      ? threshold.CriticalValue 
      : threshold.WarningValue;
    
    return new Alert
    {
      Name = threshold.Name,
      Message = FormatAlertMessage(threshold, severity, currentValue, thresholdValue),
      Severity = severity,
      Timestamp = DateTimeOffset.UtcNow,
      Metadata = new Dictionary<string, object>
      {
        ["metric_name"] = threshold.MetricName,
        ["current_value"] = currentValue,
        ["threshold_value"] = thresholdValue ?? 0,
        ["operator"] = threshold.Operator.ToString(),
        ["threshold_type"] = "condition_met"
      }
    };
  }
  
  private Alert CreateRecoveryAlert(AlertThreshold threshold, double currentValue)
  {
    return new Alert
    {
      Name = $"{threshold.Name}_recovery",
      Message = $"Alert {threshold.Name} recovered: {threshold.MetricName} is now {currentValue:F2}",
      Severity = AlertSeverity.Info,
      Timestamp = DateTimeOffset.UtcNow,
      Metadata = new Dictionary<string, object>
      {
        ["metric_name"] = threshold.MetricName,
        ["current_value"] = currentValue,
        ["threshold_type"] = "recovery",
        ["recovered_alert"] = threshold.Name
      }
    };
  }
  
  private static string FormatAlertMessage(AlertThreshold threshold, AlertSeverity severity, double currentValue, double? thresholdValue)
  {
    var severityText = severity.ToString().ToUpper();
    var operatorText = threshold.Operator switch
    {
      ThresholdOperator.GreaterThan => "above",
      ThresholdOperator.GreaterThanOrEqual => "at or above",
      ThresholdOperator.LessThan => "below",
      ThresholdOperator.LessThanOrEqual => "at or below",
      ThresholdOperator.Equal => "equal to",
      ThresholdOperator.NotEqual => "not equal to",
      _ => "compared to"
    };
    
    return $"{severityText}: {threshold.MetricName} is {currentValue:F2} ({operatorText} threshold of {thresholdValue:F2})";
  }
  
  private async Task ProcessAlert(Alert alert, bool isManual = false)
  {
    try
    {
      _logger.LogWarning(
        "Alert {AlertName} [{Severity}]: {Message}",
        alert.Name, alert.Severity, alert.Message);
      
      // Record alert metrics
      _metrics.RecordAlert(alert.Name, alert.Severity.ToString(), "fired");
      
      // Send notifications based on configuration
      var notifications = new List<Task>();
      
      foreach (var channel in _options.NotificationChannels)
      {
        if (alert.Severity >= channel.MinimumSeverity)
        {
          notifications.Add(SendNotification(channel, alert));
        }
      }
      
      if (notifications.Any())
      {
        await Task.WhenAll(notifications);
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to process alert {AlertName}", alert.Name);
    }
  }
  
  private async Task SendNotification(NotificationChannel channel, Alert alert)
  {
    try
    {
      switch (channel.Type)
      {
        case NotificationType.Log:
          await SendLogNotification(alert);
          break;
        
        case NotificationType.Webhook:
          if (!string.IsNullOrEmpty(channel.Endpoint))
          {
            await SendWebhookNotification(channel.Endpoint, alert);
          }
          break;
        
        case NotificationType.Email:
          _logger.LogInformation("Email notification not implemented for alert {AlertName}", alert.Name);
          break;
        
        default:
          _logger.LogWarning("Unknown notification type {NotificationType} for alert {AlertName}", 
            channel.Type, alert.Name);
          break;
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to send {NotificationType} notification for alert {AlertName}",
        channel.Type, alert.Name);
    }
  }
  
  private Task SendLogNotification(Alert alert)
  {
    var logLevel = alert.Severity switch
    {
      AlertSeverity.Critical => LogLevel.Critical,
      AlertSeverity.Warning => LogLevel.Warning,
      AlertSeverity.Info => LogLevel.Information,
      _ => LogLevel.Information
    };
    
    _logger.Log(logLevel, "ALERT NOTIFICATION: {AlertName} - {Message}", alert.Name, alert.Message);
    return Task.CompletedTask;
  }
  
  private async Task SendWebhookNotification(string endpoint, Alert alert)
  {
    if (_httpClient == null)
    {
      _logger.LogWarning("Cannot send webhook notification - HttpClient not available");
      return;
    }
    
    var payload = new
    {
      alert.Name,
      alert.Message,
      Severity = alert.Severity.ToString(),
      alert.Timestamp,
      alert.Metadata
    };
    
    var json = JsonSerializer.Serialize(payload);
    var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
    
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var response = await _httpClient.PostAsync(endpoint, content, cts.Token);
    
    if (!response.IsSuccessStatusCode)
    {
      _logger.LogWarning(
        "Webhook notification failed for alert {AlertName}: HTTP {StatusCode}",
        alert.Name, response.StatusCode);
    }
    else
    {
      _logger.LogDebug(
        "Webhook notification sent successfully for alert {AlertName}",
        alert.Name);
    }
  }
  
  public void Dispose()
  {
    if (!_disposed)
    {
      _disposed = true;
      _evaluationTimer?.Dispose();
      _httpClient?.Dispose();
      _logger.LogInformation("Alerting service disposed");
    }
  }
}

/// <summary>
/// Alert configuration options
/// </summary>
public class AlertingOptions
{
  public List<AlertThreshold> Thresholds { get; set; } = new();
  public List<NotificationChannel> NotificationChannels { get; set; } = new();
  public TimeSpan EvaluationInterval { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Alert threshold configuration
/// </summary>
public class AlertThreshold
{
  public string Name { get; set; } = string.Empty;
  public string MetricName { get; set; } = string.Empty;
  public ThresholdOperator Operator { get; set; } = ThresholdOperator.GreaterThan;
  public double? WarningValue { get; set; }
  public double? CriticalValue { get; set; }
  public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Notification channel configuration
/// </summary>
public class NotificationChannel
{
  public NotificationType Type { get; set; }
  public AlertSeverity MinimumSeverity { get; set; } = AlertSeverity.Warning;
  public string? Endpoint { get; set; }
  public Dictionary<string, string> Settings { get; set; } = new();
}

/// <summary>
/// Alert instance
/// </summary>
public class Alert
{
  public string Name { get; set; } = string.Empty;
  public string Message { get; set; } = string.Empty;
  public AlertSeverity Severity { get; set; }
  public DateTimeOffset Timestamp { get; set; }
  public Dictionary<string, object> Metadata { get; set; } = new();
}

/// <summary>
/// Current state of an alert
/// </summary>
public class AlertState
{
  public string AlertName { get; set; } = string.Empty;
  public string ThresholdName { get; set; } = string.Empty;
  public bool IsActive { get; set; }
  public AlertSeverity CurrentSeverity { get; set; }
  public double CurrentValue { get; set; }
  public DateTimeOffset LastEvaluation { get; set; }
  public DateTimeOffset LastUpdate { get; set; }
  public DateTimeOffset? LastTriggered { get; set; }
  public DateTimeOffset? LastRecovered { get; set; }
  public DateTimeOffset? SuppressedUntil { get; set; }
  public int EvaluationCount { get; set; }
  public int FireCount { get; set; }
  public int RecoveryCount { get; set; }
}

/// <summary>
/// Alert severity levels
/// </summary>
public enum AlertSeverity
{
  Info = 1,
  Warning = 2,
  Critical = 3
}

/// <summary>
/// Threshold comparison operators
/// </summary>
public enum ThresholdOperator
{
  GreaterThan,
  GreaterThanOrEqual,
  LessThan,
  LessThanOrEqual,
  Equal,
  NotEqual
}

/// <summary>
/// Notification types
/// </summary>
public enum NotificationType
{
  Log,
  Webhook,
  Email
}