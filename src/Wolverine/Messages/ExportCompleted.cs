using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.Messages;

/// <summary>
/// Event published when an export completes successfully
/// </summary>
public class ExportCompleted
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
  /// Type of export that completed
  /// </summary>
  public required ExportType ExportType { get; set; }

  /// <summary>
  /// Detailed results from the export operation
  /// </summary>
  public required ExportResult Result { get; set; }

  /// <summary>
  /// Duration of the export operation
  /// </summary>
  public TimeSpan Duration { get; set; }

  /// <summary>
  /// Start time of the export
  /// </summary>
  public DateTimeOffset StartedAt { get; set; }

  /// <summary>
  /// Completion time of the export
  /// </summary>
  public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.UtcNow;

  /// <summary>
  /// Whether this was a manually triggered export
  /// </summary>
  public bool ManuallyTriggered { get; set; }

  /// <summary>
  /// User who triggered the export (if manual)
  /// </summary>
  public string? TriggeredBy { get; set; }

  /// <summary>
  /// Performance metrics from the export
  /// </summary>
  public ExportMetrics Metrics { get; set; } = new();

  /// <summary>
  /// Files created during the export
  /// </summary>
  public List<string> FilesCreated { get; set; } = new();

  /// <summary>
  /// Additional metadata
  /// </summary>
  public Dictionary<string, object> Metadata { get; set; } = new();
}

/// <summary>
/// Performance metrics for export operations
/// </summary>
public class ExportMetrics
{
  /// <summary>
  /// Total records processed
  /// </summary>
  public long TotalRecordsProcessed { get; set; }

  /// <summary>
  /// Records processed per second
  /// </summary>
  public double RecordsPerSecond { get; set; }

  /// <summary>
  /// Total data size processed in bytes
  /// </summary>
  public long TotalDataSize { get; set; }

  /// <summary>
  /// Data processing rate in MB/s
  /// </summary>
  public double DataRateMbps { get; set; }

  /// <summary>
  /// Number of files written
  /// </summary>
  public int FilesWritten { get; set; }

  /// <summary>
  /// Average file size in bytes
  /// </summary>
  public long AverageFileSize { get; set; }

  /// <summary>
  /// Peak memory usage in bytes
  /// </summary>
  public long PeakMemoryUsage { get; set; }

  /// <summary>
  /// Number of retries that occurred
  /// </summary>
  public int RetryCount { get; set; }

  /// <summary>
  /// Time spent on database queries
  /// </summary>
  public TimeSpan DatabaseTime { get; set; }

  /// <summary>
  /// Time spent on data transformation
  /// </summary>
  public TimeSpan TransformationTime { get; set; }

  /// <summary>
  /// Time spent writing files
  /// </summary>
  public TimeSpan WriteTime { get; set; }
}