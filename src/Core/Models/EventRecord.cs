namespace Critter.Analytics.Core.Models;

/// <summary>
/// Represents an event record for streaming exports
/// </summary>
public class EventRecord
{
  /// <summary>
  /// Unique identifier of the event
  /// </summary>
  public required Guid Id { get; init; }

  /// <summary>
  /// Stream identifier that contains this event
  /// </summary>
  public required Guid StreamId { get; init; }

  /// <summary>
  /// Stream key (aggregate ID)
  /// </summary>
  public string? StreamKey { get; init; }

  /// <summary>
  /// Version of the event within the stream
  /// </summary>
  public required long Version { get; init; }

  /// <summary>
  /// Global sequence number of the event
  /// </summary>
  public required long Sequence { get; init; }

  /// <summary>
  /// Type name of the event
  /// </summary>
  public required string EventType { get; init; }

  /// <summary>
  /// Serialized event data
  /// </summary>
  public required object Data { get; init; }

  /// <summary>
  /// Event metadata/headers
  /// </summary>
  public Dictionary<string, object>? Metadata { get; init; }

  /// <summary>
  /// Timestamp when the event was created
  /// </summary>
  public required DateTimeOffset Timestamp { get; init; }

  /// <summary>
  /// Tenant identifier for multi-tenant scenarios
  /// </summary>
  public string? TenantId { get; init; }

  /// <summary>
  /// Correlation ID for tracking related events
  /// </summary>
  public string? CorrelationId { get; init; }

  /// <summary>
  /// Causation ID for event sourcing
  /// </summary>
  public string? CausationId { get; init; }

  /// <summary>
  /// User who triggered the event
  /// </summary>
  public string? UserId { get; init; }
}