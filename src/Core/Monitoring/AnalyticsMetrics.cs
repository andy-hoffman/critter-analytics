using System.Diagnostics.Metrics;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Comprehensive metrics collection for analytics operations using OpenTelemetry
/// </summary>
public class AnalyticsMetrics : IDisposable
{
  private readonly Meter _meter;
  private readonly ILogger<AnalyticsMetrics> _logger;
  
  // Counters
  private readonly Counter<long> _eventsExported;
  private readonly Counter<long> _eventsBuffered;
  private readonly Counter<long> _eventsDropped;
  private readonly Counter<long> _exportOperations;
  private readonly Counter<long> _exportErrors;
  private readonly Counter<long> _storageOperations;
  private readonly Counter<long> _storageErrors;
  
  // Histograms
  private readonly Histogram<double> _exportDuration;
  private readonly Histogram<long> _exportBatchSize;
  private readonly Histogram<long> _exportFileSize;
  private readonly Histogram<double> _bufferWaitTime;
  private readonly Histogram<double> _storageOperationDuration;
  
  // Gauges (using ObservableGauge)
  private readonly ObservableGauge<int> _bufferUtilization;
  private readonly ObservableGauge<int> _activeExports;
  private readonly ObservableGauge<long> _lastExportTimestamp;
  private readonly ObservableGauge<double> _bufferThroughput;
  
  private readonly object _stateLock = new();
  private volatile bool _disposed;
  
  // State for gauges
  private int _currentBufferCount;
  private int _currentBufferCapacity = 1;
  private int _currentActiveExports;
  private long _currentLastExportTimestamp;
  private double _currentBufferThroughput;
  
  public AnalyticsMetrics(ILogger<AnalyticsMetrics> logger)
  {
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    
    // Create meter with version info
    _meter = new Meter("Critter.Analytics", "1.0.0");
    
    // Initialize counters
    _eventsExported = _meter.CreateCounter<long>(
      "analytics.events.exported.total",
      "events",
      "Total number of events exported to storage");
    
    _eventsBuffered = _meter.CreateCounter<long>(
      "analytics.events.buffered.total", 
      "events",
      "Total number of events added to buffer");
    
    _eventsDropped = _meter.CreateCounter<long>(
      "analytics.events.dropped.total",
      "events", 
      "Total number of events dropped due to buffer full");
    
    _exportOperations = _meter.CreateCounter<long>(
      "analytics.exports.total",
      "operations",
      "Total number of export operations");
    
    _exportErrors = _meter.CreateCounter<long>(
      "analytics.exports.errors.total",
      "errors",
      "Total number of export operation errors");
    
    _storageOperations = _meter.CreateCounter<long>(
      "analytics.storage.operations.total",
      "operations", 
      "Total number of storage operations");
    
    _storageErrors = _meter.CreateCounter<long>(
      "analytics.storage.errors.total",
      "errors",
      "Total number of storage operation errors");
    
    // Initialize histograms
    _exportDuration = _meter.CreateHistogram<double>(
      "analytics.export.duration.seconds",
      "seconds",
      "Duration of export operations");
    
    _exportBatchSize = _meter.CreateHistogram<long>(
      "analytics.export.batch_size.count",
      "events",
      "Number of events in each export batch");
    
    _exportFileSize = _meter.CreateHistogram<long>(
      "analytics.export.file_size.bytes", 
      "bytes",
      "Size of exported files");
    
    _bufferWaitTime = _meter.CreateHistogram<double>(
      "analytics.buffer.wait_time.seconds",
      "seconds", 
      "Time spent waiting on buffer operations");
    
    _storageOperationDuration = _meter.CreateHistogram<double>(
      "analytics.storage.operation.duration.seconds",
      "seconds",
      "Duration of storage operations");
    
    // Initialize gauges
    _bufferUtilization = _meter.CreateObservableGauge<int>(
      "analytics.buffer.utilization.percent",
      () => CalculateBufferUtilization(),
      "%",
      "Current buffer utilization percentage");
    
    _activeExports = _meter.CreateObservableGauge<int>(
      "analytics.exports.active.count",
      () => _currentActiveExports,
      "operations",
      "Number of currently active export operations");
    
    _lastExportTimestamp = _meter.CreateObservableGauge<long>(
      "analytics.export.last_timestamp.unixtime",
      () => _currentLastExportTimestamp,
      "unixtime", 
      "Timestamp of last successful export");
    
    _bufferThroughput = _meter.CreateObservableGauge<double>(
      "analytics.buffer.throughput.events_per_second",
      () => _currentBufferThroughput,
      "events/sec",
      "Current buffer throughput rate");
    
    _logger.LogInformation("Analytics metrics initialized with OpenTelemetry");
  }
  
  // Event metrics
  public void RecordEventsExported(long count, Dictionary<string, object>? tags = null)
  {
    var tagList = CreateTagList(tags);
    _eventsExported.Add(count, tagList);
  }
  
  public void RecordEventBuffered(Dictionary<string, object>? tags = null)
  {
    var tagList = CreateTagList(tags);
    _eventsBuffered.Add(1, tagList);
    
    lock (_stateLock)
    {
      _currentBufferCount++;
    }
  }
  
  public void RecordEventDropped(Dictionary<string, object>? tags = null)
  {
    var tagList = CreateTagList(tags);
    _eventsDropped.Add(1, tagList);
  }
  
  public void RecordEventTaken(Dictionary<string, object>? tags = null)
  {
    var tagList = CreateTagList(tags);
    
    lock (_stateLock)
    {
      if (_currentBufferCount > 0)
      {
        _currentBufferCount--;
      }
    }
  }
  
  // Export metrics
  public void RecordExportOperation(
    string exportType, 
    TimeSpan duration, 
    long batchSize, 
    long fileSize,
    bool success,
    Dictionary<string, object>? tags = null)
  {
    var allTags = new Dictionary<string, object>
    {
      ["export_type"] = exportType,
      ["success"] = success
    };
    
    if (tags != null)
    {
      foreach (var tag in tags)
      {
        allTags[tag.Key] = tag.Value;
      }
    }
    
    var tagList = CreateTagList(allTags);
    
    _exportOperations.Add(1, tagList);
    
    if (success)
    {
      _exportDuration.Record(duration.TotalSeconds, tagList);
      _exportBatchSize.Record(batchSize, tagList);
      
      if (fileSize > 0)
      {
        _exportFileSize.Record(fileSize, tagList);
      }
      
      lock (_stateLock)
      {
        _currentLastExportTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
      }
    }
    else
    {
      _exportErrors.Add(1, tagList);
    }
  }
  
  // Storage metrics  
  public void RecordStorageOperation(
    string operation,
    TimeSpan duration,
    bool success,
    Dictionary<string, object>? tags = null)
  {
    var allTags = new Dictionary<string, object>
    {
      ["operation"] = operation,
      ["success"] = success
    };
    
    if (tags != null)
    {
      foreach (var tag in tags)
      {
        allTags[tag.Key] = tag.Value;
      }
    }
    
    var tagList = CreateTagList(allTags);
    
    _storageOperations.Add(1, tagList);
    _storageOperationDuration.Record(duration.TotalSeconds, tagList);
    
    if (!success)
    {
      _storageErrors.Add(1, tagList);
    }
  }
  
  // Buffer metrics
  public void RecordBufferWaitTime(TimeSpan waitTime, Dictionary<string, object>? tags = null)
  {
    var tagList = CreateTagList(tags);
    _bufferWaitTime.Record(waitTime.TotalSeconds, tagList);
  }
  
  public void UpdateBufferState(int currentCount, int capacity, double throughput)
  {
    lock (_stateLock)
    {
      _currentBufferCount = currentCount;
      _currentBufferCapacity = Math.Max(capacity, 1); // Avoid division by zero
      _currentBufferThroughput = throughput;
    }
  }
  
  public void IncrementActiveExports()
  {
    lock (_stateLock)
    {
      _currentActiveExports++;
    }
  }
  
  public void DecrementActiveExports()
  {
    lock (_stateLock)
    {
      if (_currentActiveExports > 0)
      {
        _currentActiveExports--;
      }
    }
  }
  
  // Health check metrics
  public void RecordHealthCheck(
    string checkName,
    TimeSpan duration,
    bool healthy,
    Dictionary<string, object>? tags = null)
  {
    var allTags = new Dictionary<string, object>
    {
      ["check_name"] = checkName,
      ["healthy"] = healthy
    };
    
    if (tags != null)
    {
      foreach (var tag in tags)
      {
        allTags[tag.Key] = tag.Value;
      }
    }
    
    var tagList = CreateTagList(allTags);
    
    var healthCheckDuration = _meter.CreateHistogram<double>(
      "analytics.health_check.duration.seconds",
      "seconds",
      "Duration of health check operations");
    
    var healthCheckStatus = _meter.CreateCounter<long>(
      "analytics.health_check.total",
      "checks",
      "Total number of health checks performed");
    
    healthCheckDuration.Record(duration.TotalSeconds, tagList);
    healthCheckStatus.Add(1, tagList);
  }
  
  // Alert metrics
  public void RecordAlert(
    string alertName,
    string severity,
    string status, // "fired", "resolved", "suppressed"
    Dictionary<string, object>? tags = null)
  {
    var allTags = new Dictionary<string, object>
    {
      ["alert_name"] = alertName,
      ["severity"] = severity,
      ["status"] = status
    };
    
    if (tags != null)
    {
      foreach (var tag in tags)
      {
        allTags[tag.Key] = tag.Value;
      }
    }
    
    var tagList = CreateTagList(allTags);
    
    var alertsCounter = _meter.CreateCounter<long>(
      "analytics.alerts.total", 
      "alerts",
      "Total number of alerts generated");
    
    alertsCounter.Add(1, tagList);
  }
  
  // Performance metrics
  public MetricsSnapshot GetSnapshot()
  {
    lock (_stateLock)
    {
      return new MetricsSnapshot
      {
        BufferUtilization = CalculateBufferUtilization(),
        ActiveExports = _currentActiveExports,
        LastExportTimestamp = _currentLastExportTimestamp,
        BufferThroughput = _currentBufferThroughput,
        Timestamp = DateTimeOffset.UtcNow
      };
    }
  }
  
  private int CalculateBufferUtilization()
  {
    lock (_stateLock)
    {
      if (_currentBufferCapacity == 0) return 0;
      return (int)Math.Round((_currentBufferCount / (double)_currentBufferCapacity) * 100);
    }
  }
  
  private static TagList CreateTagList(Dictionary<string, object>? tags)
  {
    var tagList = new TagList();
    
    if (tags != null)
    {
      foreach (var tag in tags)
      {
        tagList.Add(tag.Key, tag.Value);
      }
    }
    
    return tagList;
  }
  
  public void Dispose()
  {
    if (!_disposed)
    {
      _disposed = true;
      _meter?.Dispose();
      _logger.LogInformation("Analytics metrics disposed");
    }
  }
}

/// <summary>
/// Snapshot of current metrics state
/// </summary>
public record MetricsSnapshot
{
  public int BufferUtilization { get; init; }
  public int ActiveExports { get; init; }
  public long LastExportTimestamp { get; init; }
  public double BufferThroughput { get; init; }
  public DateTimeOffset Timestamp { get; init; }
}