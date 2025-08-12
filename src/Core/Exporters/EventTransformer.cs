using System.Text.Json;
using JasperFx.Events;
using Marten.Events;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Transforms Marten events to denormalized format for analytics export
/// </summary>
public class EventTransformer
{
  private readonly ILogger<EventTransformer> _logger;
  private readonly JsonSerializerOptions _jsonOptions;

  public EventTransformer(ILogger<EventTransformer>? logger = null)
  {
    _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<EventTransformer>.Instance;
    _jsonOptions = new JsonSerializerOptions
    {
      PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
      WriteIndented = false,
      DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
  }

  /// <summary>
  /// Transform a collection of Marten events to denormalized export format
  /// </summary>
  public async Task<IList<ExportedEvent>> TransformEventsAsync(
    IEnumerable<IEvent> events,
    CancellationToken cancellationToken = default)
  {
    var results = new List<ExportedEvent>();
    var transformedCount = 0;

    foreach (var @event in events)
    {
      if (cancellationToken.IsCancellationRequested)
        break;

      try
      {
        var exportedEvent = await TransformSingleEventAsync(@event, cancellationToken);
        results.Add(exportedEvent);
        transformedCount++;
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to transform event {EventId} of type {EventType}", 
          @event.Id, @event.EventTypeName);
        
        // Add a failed transformation record to maintain data integrity
        results.Add(CreateFailedTransformationRecord(@event, ex));
      }
    }

    _logger.LogDebug("Transformed {TransformedCount} events to export format", transformedCount);
    return results;
  }

  /// <summary>
  /// Transform a single event to export format
  /// </summary>
  public Task<ExportedEvent> TransformSingleEventAsync(
    IEvent @event,
    CancellationToken cancellationToken = default)
  {
    var eventData = SerializeEventData(@event.Data);
    var eventHeaders = SerializeHeaders(@event.Headers);

    return Task.FromResult(new ExportedEvent
    {
      // Event Identity
      EventId = @event.Id,
      EventType = @event.EventTypeName,
      EventVersion = (int)@event.Version,
      Sequence = @event.Sequence,

      // Stream Information
      StreamId = @event.StreamId.ToString(),
      StreamType = DetermineStreamType(@event),

      // Timing Information
      Timestamp = @event.Timestamp,
      CreatedAt = @event.Timestamp, // Marten typically uses same timestamp
      
      // Event Data
      EventData = eventData,
      EventDataType = @event.Data?.GetType().FullName ?? "",
      
      // Metadata
      Headers = eventHeaders,
      CorrelationId = ExtractCorrelationId(@event),
      CausationId = ExtractCausationId(@event),
      UserId = ExtractUserId(@event),
      
      // Additional Analytics Fields
      DotNetType = @event.EventType?.FullName,
      AggregateVersion = (int)@event.Version,
      
      // Partitioning Fields (computed)
      Year = @event.Timestamp.Year,
      Month = @event.Timestamp.Month,
      Day = @event.Timestamp.Day,
      Hour = @event.Timestamp.Hour,
      Date = DateOnly.FromDateTime(@event.Timestamp.Date),
      
      // Processing Metadata
      ExportedAt = DateTimeOffset.UtcNow,
      ProcessingVersion = "1.0"
    });
  }

  /// <summary>
  /// Transform events and group by partition for efficient writing
  /// </summary>
  public async Task<Dictionary<PartitionKey, List<ExportedEvent>>> TransformAndPartitionEventsAsync(
    IEnumerable<IEvent> events,
    CancellationToken cancellationToken = default)
  {
    var partitionedEvents = new Dictionary<PartitionKey, List<ExportedEvent>>();
    
    foreach (var @event in events)
    {
      if (cancellationToken.IsCancellationRequested)
        break;

      try
      {
        var exportedEvent = await TransformSingleEventAsync(@event, cancellationToken);
        var partitionKey = CreatePartitionKey(exportedEvent);

        if (!partitionedEvents.ContainsKey(partitionKey))
          partitionedEvents[partitionKey] = new List<ExportedEvent>();

        partitionedEvents[partitionKey].Add(exportedEvent);
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to transform and partition event {EventId}", @event.Id);
      }
    }

    _logger.LogDebug("Partitioned events into {PartitionCount} partitions", partitionedEvents.Count);
    return partitionedEvents;
  }

  private string SerializeEventData(object? eventData)
  {
    if (eventData == null)
      return "{}";

    try
    {
      return JsonSerializer.Serialize(eventData, _jsonOptions);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to serialize event data of type {EventType}", 
        eventData.GetType().FullName);
      
      // Fallback to basic object representation
      return JsonSerializer.Serialize(new
      {
        type = eventData.GetType().FullName,
        serialization_error = ex.Message,
        toString = eventData.ToString()
      }, _jsonOptions);
    }
  }

  private string SerializeHeaders(IReadOnlyDictionary<string, object>? headers)
  {
    if (headers == null || headers.Count == 0)
      return "{}";

    try
    {
      var headerDict = headers.ToDictionary(
        kvp => kvp.Key, 
        kvp => kvp.Value?.ToString() ?? "");
      
      return JsonSerializer.Serialize(headerDict, _jsonOptions);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to serialize event headers");
      return "{}";
    }
  }

  private string DetermineStreamType(IEvent @event)
  {
    // Try to extract stream type from stream key or headers
    var streamKey = @event.StreamKey;
    if (!string.IsNullOrEmpty(streamKey) && streamKey.Contains(':'))
    {
      return streamKey.Split(':')[0];
    }

    // Fallback to extracting from event type name
    var eventTypeName = @event.EventTypeName;
    if (eventTypeName.Contains('.'))
    {
      var parts = eventTypeName.Split('.');
      return parts.Length > 1 ? parts[^2] : "Unknown"; // Second to last part
    }

    return "Unknown";
  }

  private string? ExtractCorrelationId(IEvent @event)
  {
    return @event.Headers?.TryGetValue("CorrelationId", out var correlationId) == true
      ? correlationId?.ToString()
      : null;
  }

  private string? ExtractCausationId(IEvent @event)
  {
    return @event.Headers?.TryGetValue("CausationId", out var causationId) == true
      ? causationId?.ToString()
      : null;
  }

  private string? ExtractUserId(IEvent @event)
  {
    // Try multiple common header keys for user identification
    var userIdKeys = new[] { "UserId", "User-Id", "user_id", "ActorId", "CommandedBy" };
    
    foreach (var key in userIdKeys)
    {
      if (@event.Headers?.TryGetValue(key, out var userId) == true && userId != null)
        return userId.ToString();
    }

    return null;
  }

  private PartitionKey CreatePartitionKey(ExportedEvent exportedEvent)
  {
    return new PartitionKey(
      exportedEvent.EventType,
      exportedEvent.Year,
      exportedEvent.Month,
      exportedEvent.Day,
      exportedEvent.Hour);
  }

  private ExportedEvent CreateFailedTransformationRecord(IEvent @event, Exception exception)
  {
    return new ExportedEvent
    {
      EventId = @event.Id,
      EventType = "TransformationFailed",
      EventVersion = (int)@event.Version,
      Sequence = @event.Sequence,
      StreamId = @event.StreamId.ToString(),
      StreamType = "System",
      Timestamp = @event.Timestamp,
      CreatedAt = @event.Timestamp,
      EventData = JsonSerializer.Serialize(new
      {
        original_event_type = @event.EventTypeName,
        error_message = exception.Message,
        error_type = exception.GetType().Name
      }, _jsonOptions),
      EventDataType = "TransformationError",
      Headers = "{}",
      Year = @event.Timestamp.Year,
      Month = @event.Timestamp.Month,
      Day = @event.Timestamp.Day,
      Hour = @event.Timestamp.Hour,
      Date = DateOnly.FromDateTime(@event.Timestamp.Date),
      ExportedAt = DateTimeOffset.UtcNow,
      ProcessingVersion = "1.0"
    };
  }
}

/// <summary>
/// Denormalized event structure optimized for analytics
/// </summary>
public class ExportedEvent
{
  // Event Identity
  public Guid EventId { get; set; }
  public string EventType { get; set; } = string.Empty;
  public int EventVersion { get; set; }
  public long Sequence { get; set; }

  // Stream Information
  public string StreamId { get; set; } = string.Empty;
  public string StreamType { get; set; } = string.Empty;

  // Timing Information
  public DateTimeOffset Timestamp { get; set; }
  public DateTimeOffset CreatedAt { get; set; }
  
  // Event Data
  public string EventData { get; set; } = string.Empty;
  public string EventDataType { get; set; } = string.Empty;
  
  // Metadata
  public string Headers { get; set; } = string.Empty;
  public string? CorrelationId { get; set; }
  public string? CausationId { get; set; }
  public string? UserId { get; set; }
  
  // Additional Analytics Fields
  public string? DotNetType { get; set; }
  public int AggregateVersion { get; set; }
  
  // Partitioning Fields (computed for efficient querying)
  public int Year { get; set; }
  public int Month { get; set; }
  public int Day { get; set; }
  public int Hour { get; set; }
  public DateOnly Date { get; set; }
  
  // Processing Metadata
  public DateTimeOffset ExportedAt { get; set; }
  public string ProcessingVersion { get; set; } = string.Empty;
}

/// <summary>
/// Partition key for grouping events
/// </summary>
public record PartitionKey(string EventType, int Year, int Month, int Day, int Hour)
{
  public override string ToString() => $"{EventType}/{Year:D4}/{Month:D2}/{Day:D2}/{Hour:D2}";
}