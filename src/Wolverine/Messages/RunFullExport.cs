namespace Critter.Analytics.Wolverine.Messages;

/// <summary>
/// Command to run a full export
/// </summary>
public class RunFullExport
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
  /// Whether to include all data types
  /// </summary>
  public bool IncludeAllTypes { get; set; } = true;

  /// <summary>
  /// Specific data types to export if not including all
  /// </summary>
  public List<ExportDataType> DataTypes { get; set; } = new();

  /// <summary>
  /// Timestamp when command was created
  /// </summary>
  public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Types of data that can be exported
/// </summary>
public enum ExportDataType
{
  EventStreams,
  Aggregates,
  TimeSeries,
  Custom
}

/// <summary>
/// Progress reporting for long-running full exports
/// </summary>
public class FullExportProgress
{
  /// <summary>
  /// Correlation ID linking to the export command
  /// </summary>
  public required string CorrelationId { get; set; }

  /// <summary>
  /// Schedule name
  /// </summary>
  public required string ScheduleName { get; set; }

  /// <summary>
  /// Current stage of the export
  /// </summary>
  public required string Stage { get; set; }

  /// <summary>
  /// Percentage complete (0-100)
  /// </summary>
  public double PercentComplete { get; set; }

  /// <summary>
  /// Records processed so far
  /// </summary>
  public long RecordsProcessed { get; set; }

  /// <summary>
  /// Estimated total records
  /// </summary>
  public long? EstimatedTotal { get; set; }

  /// <summary>
  /// Files written so far
  /// </summary>
  public int FilesWritten { get; set; }

  /// <summary>
  /// Current data type being processed
  /// </summary>
  public ExportDataType? CurrentDataType { get; set; }

  /// <summary>
  /// Timestamp of this progress update
  /// </summary>
  public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}