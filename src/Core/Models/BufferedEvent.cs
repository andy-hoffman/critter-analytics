namespace Critter.Analytics.Core.Models;

/// <summary>
/// Wrapper for events in the real-time buffer with associated metadata
/// </summary>
public class BufferedEvent
{
  /// <summary>
  /// The unique identifier of the event stream
  /// </summary>
  public required string StreamId { get; init; }

  /// <summary>
  /// The type name of the stream/aggregate
  /// </summary>
  public required string StreamType { get; init; }

  /// <summary>
  /// The actual event object
  /// </summary>
  public required object Event { get; init; }

  /// <summary>
  /// When the event was captured for export
  /// </summary>
  public required DateTimeOffset Timestamp { get; init; }

  /// <summary>
  /// Optional event version within the stream
  /// </summary>
  public long? Version { get; init; }

  /// <summary>
  /// Optional correlation identifier for tracking related events
  /// </summary>
  public string? CorrelationId { get; init; }

  /// <summary>
  /// Optional causation identifier for event sourcing
  /// </summary>
  public string? CausationId { get; init; }

  /// <summary>
  /// Event type name for partitioning
  /// </summary>
  public string EventType { get; init; } = string.Empty;

  /// <summary>
  /// Estimated size in bytes for memory management
  /// </summary>
  public int EstimatedSizeBytes { get; init; }

  /// <summary>
  /// Unique identifier of the event (from Marten)
  /// </summary>
  public Guid EventId { get; init; }

  /// <summary>
  /// Event sequence number in the global event store
  /// </summary>
  public long Sequence { get; init; }
  
  /// <summary>
  /// Alias for Sequence to match subscription naming
  /// </summary>
  public long SequenceNumber 
  { 
    get => Sequence; 
    init => Sequence = value; 
  }

  /// <summary>
  /// User identifier associated with the event
  /// </summary>
  public string? UserId { get; init; }

  /// <summary>
  /// User name associated with the event
  /// </summary>
  public string? UserName { get; init; }

  /// <summary>
  /// Additional metadata associated with the event
  /// </summary>
  public Dictionary<string, object>? Metadata { get; init; }
}