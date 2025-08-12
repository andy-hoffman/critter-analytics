namespace Critter.Analytics.Wolverine.Messages;

/// <summary>
/// Command to run an incremental export
/// </summary>
public class RunIncrementalExport
{
  /// <summary>
  /// Name of the schedule that triggered this export
  /// </summary>
  public required string ScheduleName { get; set; }

  /// <summary>
  /// Start timestamp for the export range
  /// </summary>
  public DateTimeOffset FromTimestamp { get; set; }

  /// <summary>
  /// End timestamp for the export range
  /// </summary>
  public DateTimeOffset ToTimestamp { get; set; }

  /// <summary>
  /// Starting sequence number for incremental export
  /// </summary>
  public long FromSequence { get; set; }

  /// <summary>
  /// Whether this was manually triggered
  /// </summary>
  public bool ManuallyTriggered { get; set; } = false;

  /// <summary>
  /// Correlation ID for tracking related operations
  /// </summary>
  public string CorrelationId { get; set; } = Guid.NewGuid().ToString();

  /// <summary>
  /// User who triggered the export (if manual)
  /// </summary>
  public string? TriggeredBy { get; set; }

  /// <summary>
  /// Override options for this export
  /// </summary>
  public ExportOverrideOptions? Overrides { get; set; }

  /// <summary>
  /// Maximum execution time for this export
  /// </summary>
  public TimeSpan? Timeout { get; set; }

  /// <summary>
  /// Timestamp when command was created
  /// </summary>
  public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Options to override default export behavior
/// </summary>
public class ExportOverrideOptions
{
  /// <summary>
  /// Override batch size for this export
  /// </summary>
  public int? BatchSize { get; set; }

  /// <summary>
  /// Override deduplication setting
  /// </summary>
  public bool? EnableDeduplication { get; set; }

  /// <summary>
  /// Override backpressure setting
  /// </summary>
  public bool? EnableBackpressure { get; set; }

  /// <summary>
  /// Specific event types to include (null means all)
  /// </summary>
  public List<string>? EventTypes { get; set; }

  /// <summary>
  /// Custom metadata for this export
  /// </summary>
  public Dictionary<string, object> Metadata { get; set; } = new();
}