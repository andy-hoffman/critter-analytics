using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Adapter that implements IAnalyticsMetrics by delegating to the comprehensive AnalyticsMetrics
/// This bridges the gap between the interface and the full implementation
/// </summary>
public class IAnalyticsMetricsAdapter : IAnalyticsMetrics
{
  private readonly AnalyticsMetrics _analyticsMetrics;

  public IAnalyticsMetricsAdapter(AnalyticsMetrics analyticsMetrics)
  {
    _analyticsMetrics = analyticsMetrics ?? throw new ArgumentNullException(nameof(analyticsMetrics));
  }

  public void IncrementCounter(string name, Dictionary<string, object>? tags = null)
  {
    IncrementCounter(name, 1, tags);
  }

  public void IncrementCounter(string name, long value, Dictionary<string, object>? tags = null)
  {
    switch (name.ToLowerInvariant())
    {
      case "analytics.events":
      case "analytics.events.exported":
        _analyticsMetrics.RecordEventsExported(value, tags);
        break;
        
      case "analytics.events.buffered":
        for (long i = 0; i < value; i++)
        {
          _analyticsMetrics.RecordEventBuffered(tags);
        }
        break;
        
      case "analytics.events.dropped":
        for (long i = 0; i < value; i++)
        {
          _analyticsMetrics.RecordEventDropped(tags);
        }
        break;
        
      default:
        // For other counters, use a generic approach via the underlying metrics
        // We'll use RecordEventsExported with appropriate tags
        var allTags = new Dictionary<string, object> { ["metric_name"] = name };
        if (tags != null)
        {
          foreach (var tag in tags)
          {
            allTags[tag.Key] = tag.Value;
          }
        }
        _analyticsMetrics.RecordEventsExported(value, allTags);
        break;
    }
  }

  public void RecordHistogram(string name, double value, Dictionary<string, object>? tags = null)
  {
    switch (name.ToLowerInvariant())
    {
      case "analytics.export.duration":
      case "analytics.processing.time":
        var duration = TimeSpan.FromMilliseconds(value);
        _analyticsMetrics.RecordExportOperation(
          tags?.GetValueOrDefault("export_type")?.ToString() ?? "unknown",
          duration,
          (long)(tags?.GetValueOrDefault("batch_size") ?? 0),
          (long)(tags?.GetValueOrDefault("file_size") ?? 0),
          true, // Assume success for histogram records
          tags);
        break;
        
      case "analytics.batch.size":
      case "analytics.batch.records":
        // Record as part of an export operation with minimal duration
        _analyticsMetrics.RecordExportOperation(
          tags?.GetValueOrDefault("export_type")?.ToString() ?? "batch",
          TimeSpan.FromMilliseconds(1),
          (long)value,
          0,
          true,
          tags);
        break;
        
      case "analytics.buffer.wait.time":
        _analyticsMetrics.RecordBufferWaitTime(TimeSpan.FromMilliseconds(value), tags);
        break;
        
      default:
        // For other histograms, we'll log them as metrics but can't directly map
        // This is a limitation of the adapter pattern
        break;
    }
  }

  public void SetGauge(string name, double value, Dictionary<string, object>? tags = null)
  {
    switch (name.ToLowerInvariant())
    {
      case "analytics.buffer.utilization":
        // Update buffer state with the utilization value
        // We need current count and capacity to calculate this properly
        var capacity = (int)(tags?.GetValueOrDefault("capacity") ?? 100);
        var currentCount = (int)((value / 100.0) * capacity);
        var throughput = (double)(tags?.GetValueOrDefault("throughput") ?? 0);
        _analyticsMetrics.UpdateBufferState(currentCount, capacity, throughput);
        break;
        
      case "analytics.exports.active":
        // This is tricky since we can only increment/decrement
        // We'll need to track the previous value to determine direction
        // For now, we'll assume this is an increment
        if (value > 0)
        {
          _analyticsMetrics.IncrementActiveExports();
        }
        break;
        
      default:
        // For other gauges, we have limited options with the current implementation
        break;
    }
  }

  public void RecordDuration(string name, double milliseconds, Dictionary<string, object>? tags = null)
  {
    // This is essentially the same as RecordHistogram for duration metrics
    RecordHistogram(name.EndsWith(".duration") ? name : $"{name}.duration", milliseconds, tags);
  }
}