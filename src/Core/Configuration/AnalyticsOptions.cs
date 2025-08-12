using System;
using System.Collections.Generic;
using Critter.Analytics.Core.Tracking;

namespace Critter.Analytics.Core.Configuration
{
  public class AnalyticsOptions
  {
    public StorageOptions Storage { get; set; } = new();
    
    public List<ExportSchedule> Schedules { get; set; } = new();
    
    public bool EnableRealTimeExport { get; set; } = false;
    
    public RealTimeExportOptions RealTimeExport { get; set; } = new();
    
    public List<Type> AggregateTypes { get; set; } = new();
    
    public List<Type> TimeSeriesProjections { get; set; } = new();
    
    public bool AutoDiscoverTypes { get; set; } = true;
    
    public PerformanceOptions Performance { get; set; } = new();
    
    public CheckpointCompactionOptions CheckpointCompaction { get; set; } = new();
    
    public EventFilterConfiguration? EventFilter { get; set; }
    
    public AggregateExportOptions? AggregateExport { get; set; }
    
    /// <summary>
    /// When true, interceptor operations complete synchronously for testing
    /// </summary>
    public bool TestMode { get; set; } = false;
    
    /// <summary>
    /// Enable export of event streams
    /// </summary>
    public bool EnableEventStreamExport { get; set; } = true;
    
    /// <summary>
    /// Enable export of aggregate snapshots
    /// </summary>
    public bool EnableAggregateExport { get; set; } = true;
    
    /// <summary>
    /// Enable export of time-series data
    /// </summary>
    public bool EnableTimeSeriesExport { get; set; } = true;
    
    /// <summary>
    /// Track export state in Marten for resumability
    /// </summary>
    public bool TrackExportState { get; set; } = true;
    
    public void Validate()
    {
      Storage?.Validate();
      
      foreach (var schedule in Schedules)
      {
        schedule?.Validate();
      }
      
      RealTimeExport?.Validate();
      Performance?.Validate();
      
      if (CheckpointCompaction.EnableCompaction)
      {
        if (CheckpointCompaction.RetentionCount <= 0)
        {
          throw new InvalidOperationException("CheckpointCompaction.RetentionCount must be greater than 0");
        }
        
        if (CheckpointCompaction.CompactionInterval <= TimeSpan.Zero)
        {
          throw new InvalidOperationException("CheckpointCompaction.CompactionInterval must be greater than zero");
        }
      }
    }
  }
}