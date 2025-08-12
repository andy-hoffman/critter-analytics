using System.Diagnostics;
using JasperFx.Events;
using Marten;
using Marten.Events.Aggregation;
using Marten.Events.Projections;
using Marten.Events;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Marten.Projections;

/// <summary>
/// Marten projection that automatically triggers analytics exports when thresholds are reached
/// This replaces polling-based export triggering with event-driven processing
/// </summary>
public class AnalyticsExportTriggerProjection : MultiStreamProjection<AnalyticsExportCheckpoint, string>
{
  private readonly ILogger<AnalyticsExportTriggerProjection> _logger;

  public AnalyticsExportTriggerProjection() 
  {
    _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<AnalyticsExportTriggerProjection>.Instance;
    ConfigureProjection();
  }

  public AnalyticsExportTriggerProjection(ILogger<AnalyticsExportTriggerProjection> logger)
  {
    _logger = logger;
    ConfigureProjection();
  }

  private void ConfigureProjection()
  {
    // Identity by date for daily/hourly export tracking
    // This groups all events by their occurrence date
    Identity<IEvent>(e => e.Timestamp.ToString("yyyy-MM-dd"));

    // Project all events to track volume and trigger exports
    ProjectEvent<IEvent>((checkpoint, @event) =>
    {
      // Initialize checkpoint if it's new
      if (checkpoint.Id == null)
      {
        checkpoint.Id = @event.Timestamp.ToString("yyyy-MM-dd");
        checkpoint.Date = @event.Timestamp.Date;
        checkpoint.EventCount = 0;
        checkpoint.LastEventSequence = 0;
        checkpoint.LastModified = DateTime.UtcNow;
        checkpoint.ShouldTriggerIncrementalExport = false;
        checkpoint.ShouldTriggerFullExport = false;
        checkpoint.EventTypeBreakdown = new Dictionary<string, int>();
        checkpoint.StreamTypeBreakdown = new Dictionary<string, int>();
      }

      // Update checkpoint with new event
      checkpoint.EventCount++;
      checkpoint.LastEventSequence = @event.Sequence;
      checkpoint.LastModified = DateTime.UtcNow;

      // Track event type breakdown for analytics
      var eventTypeName = @event.EventType?.Name ?? @event.Data?.GetType().Name ?? "Unknown";
      if (checkpoint.EventTypeBreakdown.ContainsKey(eventTypeName))
      {
        checkpoint.EventTypeBreakdown[eventTypeName]++;
      }
      else
      {
        checkpoint.EventTypeBreakdown[eventTypeName] = 1;
      }

      // Track stream type breakdown
      var streamType = @event.StreamKey ?? "Unknown";
      if (checkpoint.StreamTypeBreakdown.ContainsKey(streamType))
      {
        checkpoint.StreamTypeBreakdown[streamType]++;
      }
      else
      {
        checkpoint.StreamTypeBreakdown[streamType] = 1;
      }

      // Trigger incremental export based on configurable thresholds
      var shouldTriggerIncremental = ShouldTriggerIncrementalExport(checkpoint);
      if (shouldTriggerIncremental && !checkpoint.ShouldTriggerIncrementalExport)
      {
        checkpoint.ShouldTriggerIncrementalExport = true;
        checkpoint.IncrementalExportTriggeredAt = DateTime.UtcNow;
        
        using var activity = new Activity("AnalyticsTriggerSet").Start();
        activity?.SetTag("trigger_type", "incremental");
        activity?.SetTag("event_count", checkpoint.EventCount);
        activity?.SetTag("date", checkpoint.Date.ToString("yyyy-MM-dd"));
        
        _logger.LogInformation("Triggered incremental export for {Date} after {EventCount} events", 
          checkpoint.Date, checkpoint.EventCount);
      }

      // Trigger full export at end of day (if we haven't already)
      var shouldTriggerFull = ShouldTriggerFullExport(checkpoint);
      if (shouldTriggerFull && !checkpoint.ShouldTriggerFullExport)
      {
        checkpoint.ShouldTriggerFullExport = true;
        checkpoint.FullExportTriggeredAt = DateTime.UtcNow;
        
        _logger.LogInformation("Triggered full export for {Date} - end of day processing", 
          checkpoint.Date);
      }

      return checkpoint;
    });
  }

  /// <summary>
  /// Determines if an incremental export should be triggered
  /// </summary>
  private static bool ShouldTriggerIncrementalExport(AnalyticsExportCheckpoint checkpoint)
  {
    // Trigger every 1000 events
    const int eventThreshold = 1000;
    
    // Don't trigger too frequently (minimum 5 minutes between triggers)
    var minimumInterval = TimeSpan.FromMinutes(5);
    var timeSinceLastTrigger = checkpoint.IncrementalExportTriggeredAt.HasValue
      ? DateTime.UtcNow - checkpoint.IncrementalExportTriggeredAt.Value
      : TimeSpan.MaxValue;

    return checkpoint.EventCount > 0 && 
           checkpoint.EventCount % eventThreshold == 0 && 
           timeSinceLastTrigger >= minimumInterval;
  }

  /// <summary>
  /// Determines if a full export should be triggered (typically at end of day)
  /// </summary>
  private static bool ShouldTriggerFullExport(AnalyticsExportCheckpoint checkpoint)
  {
    var now = DateTime.UtcNow;
    var isNextDay = now.Date > checkpoint.Date;
    var hasSignificantEvents = checkpoint.EventCount >= 100; // Don't trigger for tiny volumes
    
    // Only trigger if it's the next day and we have meaningful data
    return isNextDay && hasSignificantEvents;
  }
}

/// <summary>
/// Document that tracks analytics export state and triggers
/// Used by the projection to determine when exports should be triggered
/// </summary>
public class AnalyticsExportCheckpoint
{
  public string Id { get; set; } = string.Empty;
  public DateTime Date { get; set; }
  public int EventCount { get; set; }
  public long LastEventSequence { get; set; }
  public DateTime LastModified { get; set; }

  // Export trigger flags
  public bool ShouldTriggerIncrementalExport { get; set; }
  public bool ShouldTriggerFullExport { get; set; }

  // Tracking when triggers were set
  public DateTime? IncrementalExportTriggeredAt { get; set; }
  public DateTime? FullExportTriggeredAt { get; set; }

  // Tracking when exports were actually completed
  public DateTime? LastIncrementalExportAt { get; set; }
  public DateTime? LastFullExportAt { get; set; }

  // Analytics breakdown for monitoring
  public Dictionary<string, int> EventTypeBreakdown { get; set; } = new();
  public Dictionary<string, int> StreamTypeBreakdown { get; set; } = new();

  /// <summary>
  /// Marks that an incremental export was completed
  /// </summary>
  public void MarkIncrementalExportCompleted()
  {
    ShouldTriggerIncrementalExport = false;
    LastIncrementalExportAt = DateTime.UtcNow;
  }

  /// <summary>
  /// Marks that a full export was completed
  /// </summary>
  public void MarkFullExportCompleted()
  {
    ShouldTriggerFullExport = false;
    LastFullExportAt = DateTime.UtcNow;
  }

  /// <summary>
  /// Gets the most active event type for this checkpoint
  /// </summary>
  public string? GetMostActiveEventType()
  {
    return EventTypeBreakdown.OrderByDescending(kvp => kvp.Value).FirstOrDefault().Key;
  }

  /// <summary>
  /// Gets the export frequency (events per hour) for this checkpoint
  /// </summary>
  public double GetEventsPerHour()
  {
    if (LastModified == DateTime.MinValue || EventCount == 0)
      return 0.0;

    var duration = LastModified - Date;
    return duration.TotalHours > 0 ? EventCount / duration.TotalHours : EventCount;
  }
}

/// <summary>
/// Projection that monitors export checkpoint changes and publishes Wolverine messages
/// This creates the bridge between Marten projections and Wolverine message handling
/// </summary>
public class AnalyticsExportCoordinatorProjection : MultiStreamProjection<AnalyticsExportCheckpoint, string>
{
  private readonly Wolverine.IMessageBus _messageBus;
  private readonly ILogger<AnalyticsExportCoordinatorProjection> _logger;

  public AnalyticsExportCoordinatorProjection()
  {
    _messageBus = null!; // Will be injected by container when used
    _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<AnalyticsExportCoordinatorProjection>.Instance;
    ConfigureProjection();
  }

  public AnalyticsExportCoordinatorProjection(
    Wolverine.IMessageBus messageBus,
    ILogger<AnalyticsExportCoordinatorProjection> logger)
  {
    _messageBus = messageBus;
    _logger = logger;
    ConfigureProjection();
  }

  private void ConfigureProjection()
  {
    // Identity by checkpoint id
    Identity<AnalyticsExportCheckpoint>(c => c.Id);
  }

  /// <summary>
  /// Called when a checkpoint is updated - publishes appropriate Wolverine messages
  /// </summary>
  public async Task ProjectAsync(
    AnalyticsExportCheckpoint checkpoint, 
    IDocumentSession session, 
    CancellationToken cancellationToken)
  {
    try
    {
      // Publish incremental export command if triggered
      if (checkpoint.ShouldTriggerIncrementalExport && 
          checkpoint.IncrementalExportTriggeredAt.HasValue)
      {
        var incrementalCommand = new TriggerIncrementalExport(
          checkpoint.Date,
          checkpoint.LastEventSequence - 1000, // Export last 1000 events
          checkpoint.LastEventSequence);

        await _messageBus.PublishAsync(incrementalCommand);

        _logger.LogInformation("Published incremental export command for {Date} with {EventCount} events", 
          checkpoint.Date, checkpoint.EventCount);
      }

      // Publish full export command if triggered
      if (checkpoint.ShouldTriggerFullExport && 
          checkpoint.FullExportTriggeredAt.HasValue)
      {
        var fullCommand = new TriggerFullExport(
          checkpoint.Date,
          checkpoint.EventCount);

        await _messageBus.PublishAsync(fullCommand);

        _logger.LogInformation("Published full export command for {Date}", checkpoint.Date);
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to publish export commands for checkpoint {CheckpointId}", checkpoint.Id);
      throw; // Re-throw to trigger retry in Marten async daemon
    }
  }
}

/// <summary>
/// Command to trigger full export - handled by Wolverine
/// </summary>
public record TriggerFullExport(DateTime Date, int EventCount);

/// <summary>
/// Command to trigger incremental export - handled by Wolverine  
/// </summary>
public record TriggerIncrementalExport(DateTime Date, long FromSequence, long ToSequence);