using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.Messages;

/// <summary>
/// Event published when an export fails
/// </summary>
public class ExportFailed
{
  /// <summary>
  /// Correlation ID linking to the original export command
  /// </summary>
  public required string CorrelationId { get; set; }

  /// <summary>
  /// Name of the schedule that triggered this export
  /// </summary>
  public required string ScheduleName { get; set; }

  /// <summary>
  /// Type of export that failed
  /// </summary>
  public required ExportType ExportType { get; set; }

  /// <summary>
  /// The exception that caused the failure
  /// </summary>
  public required Exception Exception { get; set; }

  /// <summary>
  /// Detailed error information
  /// </summary>
  public required string ErrorMessage { get; set; }

  /// <summary>
  /// Error category for classification
  /// </summary>
  public ExportErrorCategory Category { get; set; } = ExportErrorCategory.Unknown;

  /// <summary>
  /// Whether this error is considered transient (retryable)
  /// </summary>
  public bool IsTransient { get; set; } = true;

  /// <summary>
  /// Current retry attempt number
  /// </summary>
  public int AttemptNumber { get; set; } = 1;

  /// <summary>
  /// Maximum number of retry attempts configured
  /// </summary>
  public int MaxRetries { get; set; }

  /// <summary>
  /// Duration before failure occurred
  /// </summary>
  public TimeSpan Duration { get; set; }

  /// <summary>
  /// Start time of the export
  /// </summary>
  public DateTimeOffset StartedAt { get; set; }

  /// <summary>
  /// Time when the failure occurred
  /// </summary>
  public DateTimeOffset FailedAt { get; set; } = DateTimeOffset.UtcNow;

  /// <summary>
  /// Whether this was a manually triggered export
  /// </summary>
  public bool ManuallyTriggered { get; set; }

  /// <summary>
  /// User who triggered the export (if manual)
  /// </summary>
  public string? TriggeredBy { get; set; }

  /// <summary>
  /// Partial results if the export failed partway through
  /// </summary>
  public ExportResult? PartialResult { get; set; }

  /// <summary>
  /// Performance metrics up to the point of failure
  /// </summary>
  public ExportMetrics Metrics { get; set; } = new();

  /// <summary>
  /// Context information about what was being processed when failure occurred
  /// </summary>
  public FailureContext Context { get; set; } = new();

  /// <summary>
  /// Additional metadata about the failure
  /// </summary>
  public Dictionary<string, object> Metadata { get; set; } = new();
}

/// <summary>
/// Categories of export errors for classification and handling
/// </summary>
public enum ExportErrorCategory
{
  Unknown,
  Database,
  Storage,
  Network,
  Serialization,
  Authentication,
  Authorization,
  Configuration,
  Memory,
  Timeout,
  CircuitBreaker
}

/// <summary>
/// Context information about where a failure occurred
/// </summary>
public class FailureContext
{
  /// <summary>
  /// Stage of export where failure occurred
  /// </summary>
  public string? Stage { get; set; }

  /// <summary>
  /// Component that was executing when failure occurred
  /// </summary>
  public string? Component { get; set; }

  /// <summary>
  /// Operation being performed
  /// </summary>
  public string? Operation { get; set; }

  /// <summary>
  /// Records processed before failure
  /// </summary>
  public long RecordsProcessed { get; set; }

  /// <summary>
  /// Current batch being processed
  /// </summary>
  public int? CurrentBatch { get; set; }

  /// <summary>
  /// Size of current batch
  /// </summary>
  public int? BatchSize { get; set; }

  /// <summary>
  /// Last successful checkpoint
  /// </summary>
  public ExportCheckpoint? LastCheckpoint { get; set; }

  /// <summary>
  /// Additional context data
  /// </summary>
  public Dictionary<string, object> Data { get; set; } = new();
}