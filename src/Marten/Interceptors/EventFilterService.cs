using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.Marten.Interceptors;

/// <summary>
/// Service for filtering events based on configurable patterns
/// </summary>
public class EventFilterService
{
  private readonly ILogger<EventFilterService> _logger;
  private readonly ConcurrentDictionary<string, bool> _typeCache = new();
  private readonly ConcurrentDictionary<string, Regex> _regexCache = new();
  private readonly object _configLock = new();
  private volatile EventFilterConfiguration _config;

  public EventFilterService(
    ILogger<EventFilterService> logger,
    IOptionsMonitor<AnalyticsOptions> options)
  {
    _logger = logger;
    _config = options.CurrentValue.EventFilter ?? new EventFilterConfiguration();
    
    // Subscribe to configuration changes
    options.OnChange(opts =>
    {
      UpdateConfiguration(opts.EventFilter ?? new EventFilterConfiguration());
    });
  }

  /// <summary>
  /// Determines if an event type should be included for analytics export
  /// </summary>
  public bool ShouldIncludeEvent(string eventTypeName)
  {
    if (string.IsNullOrWhiteSpace(eventTypeName))
    {
      return false;
    }

    // Check cache first for performance
    if (_typeCache.TryGetValue(eventTypeName, out var cachedResult))
    {
      return cachedResult;
    }

    var result = EvaluateEventType(eventTypeName);
    
    // Cache the result for future lookups
    _typeCache.TryAdd(eventTypeName, result);
    
    return result;
  }

  /// <summary>
  /// Updates the filter configuration at runtime
  /// </summary>
  public void UpdateConfiguration(EventFilterConfiguration newConfig)
  {
    lock (_configLock)
    {
      _config = newConfig;
      
      // Clear caches to force re-evaluation
      _typeCache.Clear();
      _regexCache.Clear();
      
      _logger.LogInformation("Event filter configuration updated: {IncludedPatterns} included, {ExcludedPatterns} excluded",
        newConfig.IncludeEventTypes.Count,
        newConfig.ExcludeEventTypes.Count);
    }
  }

  /// <summary>
  /// Gets current filter statistics
  /// </summary>
  public EventFilterStats GetStats()
  {
    return new EventFilterStats
    {
      CachedTypeCount = _typeCache.Count,
      CompiledRegexCount = _regexCache.Count,
      IncludedPatternCount = _config.IncludeEventTypes.Count,
      ExcludedPatternCount = _config.ExcludeEventTypes.Count
    };
  }

  private bool EvaluateEventType(string eventTypeName)
  {
    var config = _config; // Capture current config to avoid locking

    try
    {
      // If no patterns are configured, include everything by default
      if (!config.IncludeEventTypes.Any() && !config.ExcludeEventTypes.Any())
      {
        return true;
      }

      // Check exclusion patterns first (they take precedence)
      if (config.ExcludeEventTypes.Any() && MatchesAnyPattern(eventTypeName, config.ExcludeEventTypes))
      {
        return false;
      }

      // If there are inclusion patterns, the event must match at least one
      if (config.IncludeEventTypes.Any())
      {
        return MatchesAnyPattern(eventTypeName, config.IncludeEventTypes);
      }

      // If only exclusion patterns exist and we didn't match any, include the event
      return true;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Error evaluating event filter for type {EventType}, defaulting to include", eventTypeName);
      return true; // Default to include on error
    }
  }

  private bool MatchesAnyPattern(string eventTypeName, IList<string> patterns)
  {
    foreach (var pattern in patterns)
    {
      if (MatchesPattern(eventTypeName, pattern))
      {
        return true;
      }
    }
    return false;
  }

  private bool MatchesPattern(string eventTypeName, string pattern)
  {
    if (string.IsNullOrWhiteSpace(pattern))
    {
      return false;
    }

    // Handle exact matches first (most common case)
    if (!pattern.Contains('*') && !pattern.Contains('?'))
    {
      return string.Equals(eventTypeName, pattern, StringComparison.OrdinalIgnoreCase);
    }

    // Handle wildcard patterns
    try
    {
      var regex = GetOrCreateRegex(pattern);
      return regex.IsMatch(eventTypeName);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Invalid regex pattern {Pattern}, treating as literal string", pattern);
      return string.Equals(eventTypeName, pattern, StringComparison.OrdinalIgnoreCase);
    }
  }

  private Regex GetOrCreateRegex(string pattern)
  {
    if (_regexCache.TryGetValue(pattern, out var cachedRegex))
    {
      return cachedRegex;
    }

    // Convert wildcard pattern to regex
    var regexPattern = "^" + Regex.Escape(pattern)
      .Replace(@"\*", ".*")
      .Replace(@"\?", ".") + "$";

    var regex = new Regex(regexPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    
    _regexCache.TryAdd(pattern, regex);
    return regex;
  }
}


/// <summary>
/// Statistics about event filtering performance
/// </summary>
public class EventFilterStats
{
  public int CachedTypeCount { get; set; }
  public int CompiledRegexCount { get; set; }
  public int IncludedPatternCount { get; set; }
  public int ExcludedPatternCount { get; set; }
}