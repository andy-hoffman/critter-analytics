namespace Critter.Analytics.Core.Configuration;

/// <summary>
/// Configuration for event filtering
/// </summary>
public class EventFilterConfiguration
{
  /// <summary>
  /// List of event type patterns to include (wildcards supported)
  /// </summary>
  public List<string> IncludeEventTypes { get; set; } = new List<string>();

  /// <summary>
  /// List of event type patterns to exclude (takes precedence over includes)
  /// </summary>
  public List<string> ExcludeEventTypes { get; set; } = new List<string>();

  /// <summary>
  /// List of stream IDs to include in the export
  /// </summary>
  public List<string> IncludeStreamIds { get; set; } = new List<string>();

  /// <summary>
  /// List of stream IDs to exclude from the export
  /// </summary>
  public List<string> ExcludeStreamIds { get; set; } = new List<string>();

  /// <summary>
  /// List of aggregate types to include in the export
  /// </summary>
  public List<string> IncludeAggregateTypes { get; set; } = new List<string>();

  /// <summary>
  /// List of aggregate types to exclude from the export
  /// </summary>
  public List<string> ExcludeAggregateTypes { get; set; } = new List<string>();

  /// <summary>
  /// Start date for filtering events (inclusive)
  /// </summary>
  public DateTime? StartDate { get; set; }

  /// <summary>
  /// End date for filtering events (exclusive)
  /// </summary>
  public DateTime? EndDate { get; set; }

  /// <summary>
  /// Minimum version number for events
  /// </summary>
  public long? MinimumVersion { get; set; }

  /// <summary>
  /// Maximum version number for events
  /// </summary>
  public long? MaximumVersion { get; set; }

  /// <summary>
  /// Property-based filters for events
  /// </summary>
  public List<PropertyFilter> PropertyFilters { get; set; } = new List<PropertyFilter>();

  /// <summary>
  /// Enable/disable event filtering entirely
  /// </summary>
  public bool Enabled { get; set; } = true;
}