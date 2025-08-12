using System.Collections.Generic;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Interface for analytics metrics collection
/// Provides methods for recording various types of metrics
/// </summary>
public interface IAnalyticsMetrics
{
  /// <summary>
  /// Increment a counter metric
  /// </summary>
  /// <param name="name">The name of the counter</param>
  /// <param name="tags">Optional tags for the metric</param>
  void IncrementCounter(string name, Dictionary<string, object>? tags = null);
  
  /// <summary>
  /// Increment a counter metric by a specific value
  /// </summary>
  /// <param name="name">The name of the counter</param>
  /// <param name="value">The value to increment by</param>
  /// <param name="tags">Optional tags for the metric</param>
  void IncrementCounter(string name, long value, Dictionary<string, object>? tags = null);
  
  /// <summary>
  /// Record a value in a histogram
  /// </summary>
  /// <param name="name">The name of the histogram</param>
  /// <param name="value">The value to record</param>
  /// <param name="tags">Optional tags for the metric</param>
  void RecordHistogram(string name, double value, Dictionary<string, object>? tags = null);
  
  /// <summary>
  /// Set a gauge to a specific value
  /// </summary>
  /// <param name="name">The name of the gauge</param>
  /// <param name="value">The value to set</param>
  /// <param name="tags">Optional tags for the metric</param>
  void SetGauge(string name, double value, Dictionary<string, object>? tags = null);
  
  /// <summary>
  /// Record the duration of an operation
  /// </summary>
  /// <param name="name">The name of the timing metric</param>
  /// <param name="milliseconds">The duration in milliseconds</param>
  /// <param name="tags">Optional tags for the metric</param>
  void RecordDuration(string name, double milliseconds, Dictionary<string, object>? tags = null);
}

/// <summary>
/// No-op implementation of IAnalyticsMetrics for when metrics are disabled
/// </summary>
public class NoOpAnalyticsMetrics : IAnalyticsMetrics
{
  public void IncrementCounter(string name, Dictionary<string, object>? tags = null) { }
  
  public void IncrementCounter(string name, long value, Dictionary<string, object>? tags = null) { }
  
  public void RecordHistogram(string name, double value, Dictionary<string, object>? tags = null) { }
  
  public void SetGauge(string name, double value, Dictionary<string, object>? tags = null) { }
  
  public void RecordDuration(string name, double milliseconds, Dictionary<string, object>? tags = null) { }
}