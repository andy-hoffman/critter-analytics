using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Wolverine;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.SideEffects;

/// <summary>
/// Wolverine side effect for capturing events in the analytics pipeline
/// This replaces Task.Run with proper non-blocking side effect processing
/// </summary>
public record AnalyticsEventCaptureSideEffect(
  object Event,
  Guid StreamId,
  string? StreamType,
  DateTime Timestamp,
  long? EventSequence = null,
  string? CorrelationId = null,
  string? CausationId = null)
{
  /// <summary>
  /// Execute the side effect to capture the event for analytics
  /// This runs outside the main transaction and doesn't block event processing
  /// </summary>
  public Task ExecuteAsync(
    IEventBuffer buffer,
    IAnalyticsMetrics metrics,
    ILogger<AnalyticsEventCaptureSideEffect> logger)
  {
    try
    {
      // Check if event should be captured based on configuration
      var eventTypeName = Event.GetType().Name;
      
      // Create buffered event with enriched metadata
      var bufferedEvent = new BufferedEvent
      {
        EventId = Guid.NewGuid(),
        Event = Event,
        StreamId = StreamId.ToString(),
        StreamType = StreamType ?? "Unknown",
        EventType = eventTypeName,
        Timestamp = Timestamp,
        Sequence = EventSequence ?? 0,
        CorrelationId = CorrelationId ?? Activity.Current?.Id,
        CausationId = CausationId,
        Version = null, // Can be set if available
        EstimatedSizeBytes = 0, // Will be calculated if needed
        UserId = null, // Can be enriched from context if available
        UserName = null, // Can be enriched from context if available
        Metadata = new Dictionary<string, object>
        {
          ["captured_via"] = "side_effect",
          ["activity_id"] = Activity.Current?.Id ?? "unknown",
          ["captured_at"] = DateTime.UtcNow
        }
      };

      // Non-blocking buffer add - drops if full rather than blocking
      var added = buffer.TryAdd(bufferedEvent);
      
      if (added)
      {
        metrics.IncrementCounter("analytics.events.captured", new Dictionary<string, object>
        {
          ["event_type"] = eventTypeName,
          ["stream_type"] = StreamType ?? "unknown"
        });
        
        logger.LogDebug("Captured event {EventType} from stream {StreamId} for analytics", 
          eventTypeName, StreamId);
      }
      else
      {
        metrics.IncrementCounter("analytics.events.dropped", new Dictionary<string, object>
        {
          ["event_type"] = eventTypeName,
          ["stream_type"] = StreamType ?? "unknown",
          ["reason"] = "buffer_full"
        });
        
        logger.LogWarning("Failed to buffer event {EventType} from stream {StreamId} - buffer may be full", 
          eventTypeName, StreamId);
      }
    }
    catch (Exception ex)
    {
      // Log but don't throw - side effects must not break the main flow
      logger.LogError(ex, "Error capturing event {EventType} for analytics", Event.GetType().Name);
      
      metrics.IncrementCounter("analytics.capture.errors", new Dictionary<string, object>
      {
        ["error_type"] = ex.GetType().Name,
        ["event_type"] = Event.GetType().Name
      });
    }
    
    return Task.CompletedTask;
  }
}

/// <summary>
/// Wolverine side effect for triggering batch processing when thresholds are reached
/// </summary>
public record AnalyticsBatchTriggerSideEffect(
  int BufferCount,
  TimeSpan TimeSinceLastFlush,
  int BatchThreshold = 1000,
  TimeSpan FlushInterval = default)
{
  public AnalyticsBatchTriggerSideEffect() : this(0, TimeSpan.Zero) 
  {
    FlushInterval = TimeSpan.FromMinutes(1);
  }

  /// <summary>
  /// Execute the side effect to potentially trigger a batch flush
  /// </summary>
  public async Task ExecuteAsync(
    IMessageBus messageBus,
    ILogger<AnalyticsBatchTriggerSideEffect> logger)
  {
    try
    {
      var shouldTrigger = BufferCount >= BatchThreshold || 
                         TimeSinceLastFlush >= FlushInterval;
      
      if (shouldTrigger)
      {
        await messageBus.PublishAsync(new ProcessBufferedEvents
        {
          TriggerReason = BufferCount >= BatchThreshold ? "threshold" : "timeout",
          BufferCount = BufferCount,
          RequestedAt = DateTime.UtcNow
        });
        
        logger.LogDebug("Triggered batch processing: {Reason}, buffer count: {Count}", 
          BufferCount >= BatchThreshold ? "threshold" : "timeout", BufferCount);
      }
    }
    catch (Exception ex)
    {
      logger.LogError(ex, "Error triggering batch processing");
    }
  }
}

/// <summary>
/// Command to process buffered events - handled by Wolverine message handlers
/// </summary>
public record ProcessBufferedEvents
{
  public string TriggerReason { get; init; } = "unknown";
  public int BufferCount { get; init; }
  public DateTime RequestedAt { get; init; }
}