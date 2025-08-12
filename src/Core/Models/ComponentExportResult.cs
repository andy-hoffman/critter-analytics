namespace Critter.Analytics.Core.Models;

/// <summary>
/// Result of a single component export operation (events, aggregates, or time-series)
/// </summary>
public class ComponentExportResult
{
  /// <summary>
  /// The type of component that was exported (e.g., "EventStreams", "Aggregates", "TimeSeries")
  /// </summary>
  public required string Type { get; init; }

  /// <summary>
  /// Whether the export was successful
  /// </summary>
  public required bool Success { get; init; }

  /// <summary>
  /// Number of records exported
  /// </summary>
  public required long RecordCount { get; init; }

  /// <summary>
  /// The highest sequence number processed (for event streams)
  /// </summary>
  public long? LastSequence { get; init; }

  /// <summary>
  /// How long the export took
  /// </summary>
  public required TimeSpan Duration { get; init; }

  /// <summary>
  /// Error message if the export failed
  /// </summary>
  public string? ErrorMessage { get; init; }

  /// <summary>
  /// Detailed exception information if available
  /// </summary>
  public Exception? Exception { get; init; }

  /// <summary>
  /// Additional metadata about the export
  /// </summary>
  public Dictionary<string, object> Metadata { get; init; } = new();

  /// <summary>
  /// Size of exported data in bytes
  /// </summary>
  public long? DataSizeBytes { get; init; }

  /// <summary>
  /// Number of files created during export
  /// </summary>
  public int? FileCount { get; init; }

  /// <summary>
  /// Paths to the exported files
  /// </summary>
  public List<string> FilePaths { get; init; } = new();

  /// <summary>
  /// Create a successful result
  /// </summary>
  public static ComponentExportResult CreateSuccess(
    string type,
    long recordCount,
    TimeSpan duration,
    long? lastSequence = null)
  {
    return new ComponentExportResult
    {
      Type = type,
      Success = true,
      RecordCount = recordCount,
      Duration = duration,
      LastSequence = lastSequence
    };
  }

  /// <summary>
  /// Create a failed result
  /// </summary>
  public static ComponentExportResult CreateFailure(
    string type,
    TimeSpan duration,
    string errorMessage,
    Exception? exception = null)
  {
    return new ComponentExportResult
    {
      Type = type,
      Success = false,
      RecordCount = 0,
      Duration = duration,
      ErrorMessage = errorMessage,
      Exception = exception
    };
  }
}