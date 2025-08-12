using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Configuration.Dynamic
{
  /// <summary>
  /// Detects and analyzes changes between analytics configurations
  /// </summary>
  public class ConfigurationChangeDetector
  {
    private readonly ILogger<ConfigurationChangeDetector> _logger;

    public ConfigurationChangeDetector(ILogger<ConfigurationChangeDetector> logger)
    {
      _logger = logger;
    }

    /// <summary>
    /// Detect changes between two configurations
    /// </summary>
    public ConfigurationChangeResult DetectChanges(
      AnalyticsOptions previous, 
      AnalyticsOptions current)
    {
      var changes = new List<ConfigurationChange>();
      
      try
      {
        // Storage changes
        DetectStorageChanges(previous.Storage, current.Storage, changes);
        
        // Schedule changes
        DetectScheduleChanges(previous.Schedules, current.Schedules, changes);
        
        // Real-time export changes
        if (previous.EnableRealTimeExport != current.EnableRealTimeExport)
        {
          changes.Add(new ConfigurationChange
          {
            Type = ConfigurationChangeType.RealTimeExport,
            Path = "EnableRealTimeExport",
            PreviousValue = previous.EnableRealTimeExport,
            NewValue = current.EnableRealTimeExport,
            Impact = ConfigurationChangeImpact.High,
            RequiresRestart = true,
            Description = "Real-time export enablement changed"
          });
        }
        
        if (previous.EnableRealTimeExport || current.EnableRealTimeExport)
        {
          DetectRealTimeExportChanges(previous.RealTimeExport, current.RealTimeExport, changes);
        }
        
        // Performance changes
        DetectPerformanceChanges(previous.Performance, current.Performance, changes);
        
        // Event filter changes
        DetectEventFilterChanges(previous.EventFilter, current.EventFilter, changes);
        
        // Aggregate export changes
        DetectAggregateExportChanges(previous.AggregateExport, current.AggregateExport, changes);
        
        // Export enablement changes
        DetectExportEnablementChanges(previous, current, changes);

        var result = new ConfigurationChangeResult
        {
          HasChanges = changes.Any(),
          Changes = changes,
          HighestImpact = changes.Any() ? changes.Max(c => c.Impact) : ConfigurationChangeImpact.None,
          RequiresRestart = changes.Any(c => c.RequiresRestart),
          Timestamp = DateTime.UtcNow
        };

        _logger.LogInformation("Configuration change detection completed: {ChangeCount} changes found, highest impact: {Impact}, restart required: {RequiresRestart}",
          result.Changes.Count, result.HighestImpact, result.RequiresRestart);

        return result;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to detect configuration changes");
        throw;
      }
    }

    private static void DetectStorageChanges(
      StorageOptions previous, 
      StorageOptions current, 
      List<ConfigurationChange> changes)
    {
      if (previous.Provider != current.Provider)
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.Storage,
          Path = "Storage.Provider",
          PreviousValue = previous.Provider,
          NewValue = current.Provider,
          Impact = ConfigurationChangeImpact.High,
          RequiresRestart = true,
          Description = "Storage provider changed"
        });
      }

      CompareProperty(previous.ConnectionString, current.ConnectionString, 
        "Storage.ConnectionString", ConfigurationChangeType.Storage, 
        ConfigurationChangeImpact.High, true, changes);

      CompareProperty(previous.BucketName, current.BucketName, 
        "Storage.BucketName", ConfigurationChangeType.Storage, 
        ConfigurationChangeImpact.High, true, changes);

      CompareProperty(previous.Region, current.Region, 
        "Storage.Region", ConfigurationChangeType.Storage, 
        ConfigurationChangeImpact.Medium, true, changes);

      CompareProperty(previous.MaxRetryAttempts, current.MaxRetryAttempts, 
        "Storage.MaxRetryAttempts", ConfigurationChangeType.Storage, 
        ConfigurationChangeImpact.Low, false, changes);

      CompareProperty(previous.RetryDelay, current.RetryDelay, 
        "Storage.RetryDelay", ConfigurationChangeType.Storage, 
        ConfigurationChangeImpact.Low, false, changes);

      CompareProperty(previous.MaxConcurrentUploads, current.MaxConcurrentUploads, 
        "Storage.MaxConcurrentUploads", ConfigurationChangeType.Storage, 
        ConfigurationChangeImpact.Medium, false, changes);
    }

    private static void DetectScheduleChanges(
      List<ExportSchedule> previous, 
      List<ExportSchedule> current, 
      List<ConfigurationChange> changes)
    {
      // Check for added schedules
      var previousNames = previous.Select(s => s.Name).ToHashSet();
      var currentNames = current.Select(s => s.Name).ToHashSet();

      foreach (var addedSchedule in currentNames.Except(previousNames))
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.Schedule,
          Path = $"Schedules[{addedSchedule}]",
          PreviousValue = null,
          NewValue = current.First(s => s.Name == addedSchedule),
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = $"Schedule '{addedSchedule}' added"
        });
      }

      // Check for removed schedules
      foreach (var removedSchedule in previousNames.Except(currentNames))
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.Schedule,
          Path = $"Schedules[{removedSchedule}]",
          PreviousValue = previous.First(s => s.Name == removedSchedule),
          NewValue = null,
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = $"Schedule '{removedSchedule}' removed"
        });
      }

      // Check for modified schedules
      foreach (var schedule in currentNames.Intersect(previousNames))
      {
        var prevSchedule = previous.First(s => s.Name == schedule);
        var currSchedule = current.First(s => s.Name == schedule);
        
        DetectSchedulePropertyChanges(prevSchedule, currSchedule, changes);
      }
    }

    private static void DetectSchedulePropertyChanges(
      ExportSchedule previous, 
      ExportSchedule current, 
      List<ConfigurationChange> changes)
    {
      var basePath = $"Schedules[{current.Name}]";

      CompareProperty(previous.Type, current.Type, 
        $"{basePath}.Type", ConfigurationChangeType.Schedule, 
        ConfigurationChangeImpact.High, true, changes);

      CompareProperty(previous.Interval, current.Interval, 
        $"{basePath}.Interval", ConfigurationChangeType.Schedule, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.DailyAt, current.DailyAt, 
        $"{basePath}.DailyAt", ConfigurationChangeType.Schedule, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.LookbackWindow, current.LookbackWindow, 
        $"{basePath}.LookbackWindow", ConfigurationChangeType.Schedule, 
        ConfigurationChangeImpact.Medium, false, changes);
    }

    private static void DetectRealTimeExportChanges(
      RealTimeExportOptions previous, 
      RealTimeExportOptions current, 
      List<ConfigurationChange> changes)
    {
      CompareProperty(previous.BufferSize, current.BufferSize, 
        "RealTimeExport.BufferSize", ConfigurationChangeType.RealTimeExport, 
        ConfigurationChangeImpact.High, true, changes);

      CompareProperty(previous.BatchSize, current.BatchSize, 
        "RealTimeExport.BatchSize", ConfigurationChangeType.RealTimeExport, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.FlushInterval, current.FlushInterval, 
        "RealTimeExport.FlushInterval", ConfigurationChangeType.RealTimeExport, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.MaxConcurrentWrites, current.MaxConcurrentWrites, 
        "RealTimeExport.MaxConcurrentWrites", ConfigurationChangeType.RealTimeExport, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.OptimalFileSize, current.OptimalFileSize, 
        "RealTimeExport.OptimalFileSize", ConfigurationChangeType.RealTimeExport, 
        ConfigurationChangeImpact.Low, false, changes);
    }

    private static void DetectPerformanceChanges(
      PerformanceOptions previous, 
      PerformanceOptions current, 
      List<ConfigurationChange> changes)
    {
      CompareProperty(previous.MaxParallelExports, current.MaxParallelExports, 
        "Performance.MaxParallelExports", ConfigurationChangeType.Performance, 
        ConfigurationChangeImpact.High, false, changes);

      CompareProperty(previous.QueryBatchSize, current.QueryBatchSize, 
        "Performance.QueryBatchSize", ConfigurationChangeType.Performance, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.EnableCircuitBreaker, current.EnableCircuitBreaker, 
        "Performance.EnableCircuitBreaker", ConfigurationChangeType.Performance, 
        ConfigurationChangeImpact.Medium, false, changes);

      CompareProperty(previous.EnableBackpressure, current.EnableBackpressure, 
        "Performance.EnableBackpressure", ConfigurationChangeType.Performance, 
        ConfigurationChangeImpact.Medium, false, changes);
    }

    private static void DetectEventFilterChanges(
      EventFilterConfiguration? previous, 
      EventFilterConfiguration? current, 
      List<ConfigurationChange> changes)
    {
      if (previous == null && current != null)
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.EventFilter,
          Path = "EventFilter",
          PreviousValue = null,
          NewValue = current,
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = "Event filter configuration added"
        });
        return;
      }

      if (previous != null && current == null)
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.EventFilter,
          Path = "EventFilter",
          PreviousValue = previous,
          NewValue = null,
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = "Event filter configuration removed"
        });
        return;
      }

      if (previous != null && current != null)
      {
        CompareStringLists(previous.IncludeEventTypes, current.IncludeEventTypes,
          "EventFilter.IncludeEventTypes", ConfigurationChangeType.EventFilter, changes);

        CompareStringLists(previous.ExcludeEventTypes, current.ExcludeEventTypes,
          "EventFilter.ExcludeEventTypes", ConfigurationChangeType.EventFilter, changes);
      }
    }

    private static void DetectAggregateExportChanges(
      AggregateExportOptions? previous, 
      AggregateExportOptions? current, 
      List<ConfigurationChange> changes)
    {
      if (previous == null && current != null)
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.AggregateExport,
          Path = "AggregateExport",
          PreviousValue = null,
          NewValue = current,
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = "Aggregate export configuration added"
        });
        return;
      }

      if (previous != null && current == null)
      {
        changes.Add(new ConfigurationChange
        {
          Type = ConfigurationChangeType.AggregateExport,
          Path = "AggregateExport",
          PreviousValue = previous,
          NewValue = null,
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = "Aggregate export configuration removed"
        });
        return;
      }

      if (previous != null && current != null)
      {
        CompareProperty(previous.BatchSize, current.BatchSize, 
          "AggregateExport.BatchSize", ConfigurationChangeType.AggregateExport, 
          ConfigurationChangeImpact.Medium, false, changes);

        CompareProperty(previous.MaxParallelQueries, current.MaxParallelQueries, 
          "AggregateExport.MaxParallelQueries", ConfigurationChangeType.AggregateExport, 
          ConfigurationChangeImpact.Medium, false, changes);
      }
    }

    private static void DetectExportEnablementChanges(
      AnalyticsOptions previous, 
      AnalyticsOptions current, 
      List<ConfigurationChange> changes)
    {
      CompareProperty(previous.EnableEventStreamExport, current.EnableEventStreamExport, 
        "EnableEventStreamExport", ConfigurationChangeType.General, 
        ConfigurationChangeImpact.High, true, changes);

      CompareProperty(previous.EnableAggregateExport, current.EnableAggregateExport, 
        "EnableAggregateExport", ConfigurationChangeType.General, 
        ConfigurationChangeImpact.High, true, changes);

      CompareProperty(previous.EnableTimeSeriesExport, current.EnableTimeSeriesExport, 
        "EnableTimeSeriesExport", ConfigurationChangeType.General, 
        ConfigurationChangeImpact.High, true, changes);
    }

    private static void CompareProperty<T>(
      T? previous, 
      T? current, 
      string path,
      ConfigurationChangeType changeType,
      ConfigurationChangeImpact impact,
      bool requiresRestart,
      List<ConfigurationChange> changes)
    {
      if (!EqualityComparer<T>.Default.Equals(previous, current))
      {
        changes.Add(new ConfigurationChange
        {
          Type = changeType,
          Path = path,
          PreviousValue = previous,
          NewValue = current,
          Impact = impact,
          RequiresRestart = requiresRestart,
          Description = $"{path} changed from '{previous}' to '{current}'"
        });
      }
    }

    private static void CompareStringLists(
      List<string> previous,
      List<string> current,
      string path,
      ConfigurationChangeType changeType,
      List<ConfigurationChange> changes)
    {
      var previousSet = previous.ToHashSet();
      var currentSet = current.ToHashSet();

      if (!previousSet.SetEquals(currentSet))
      {
        changes.Add(new ConfigurationChange
        {
          Type = changeType,
          Path = path,
          PreviousValue = previous,
          NewValue = current,
          Impact = ConfigurationChangeImpact.Medium,
          RequiresRestart = false,
          Description = $"{path} list changed"
        });
      }
    }
  }

  /// <summary>
  /// Represents a single configuration change
  /// </summary>
  public class ConfigurationChange
  {
    public ConfigurationChangeType Type { get; init; }
    public string Path { get; init; } = string.Empty;
    public object? PreviousValue { get; init; }
    public object? NewValue { get; init; }
    public ConfigurationChangeImpact Impact { get; init; }
    public bool RequiresRestart { get; init; }
    public string Description { get; init; } = string.Empty;
  }

  /// <summary>
  /// Result of configuration change detection
  /// </summary>
  public class ConfigurationChangeResult
  {
    public bool HasChanges { get; init; }
    public List<ConfigurationChange> Changes { get; init; } = new();
    public ConfigurationChangeImpact HighestImpact { get; init; }
    public bool RequiresRestart { get; init; }
    public DateTime Timestamp { get; init; }
  }

  /// <summary>
  /// Impact level of configuration changes
  /// </summary>
  public enum ConfigurationChangeImpact
  {
    None,
    Low,
    Medium,
    High
  }
}