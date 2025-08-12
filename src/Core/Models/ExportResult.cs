namespace Critter.Analytics.Core.Models;

/// <summary>
/// Overall result of an export operation containing results from multiple components
/// </summary>
public class ExportResult
{
  /// <summary>
  /// Whether the overall export was successful (all components succeeded)
  /// </summary>
  public required bool Success { get; init; }

  /// <summary>
  /// Results from individual component exports
  /// </summary>
  public required IReadOnlyList<ComponentExportResult> Results { get; init; }

  /// <summary>
  /// Total number of records exported across all components
  /// </summary>
  public long TotalRecordCount => Results.Sum(r => r.RecordCount);

  /// <summary>
  /// Total duration of the export operation
  /// </summary>
  public TimeSpan TotalDuration => Results.Any() 
    ? TimeSpan.FromTicks(Results.Max(r => r.Duration.Ticks))
    : TimeSpan.Zero;

  /// <summary>
  /// Number of components that failed
  /// </summary>
  public int FailedComponentCount => Results.Count(r => !r.Success);

  /// <summary>
  /// All error messages from failed components
  /// </summary>
  public IEnumerable<string> ErrorMessages => Results
    .Where(r => !r.Success && !string.IsNullOrEmpty(r.ErrorMessage))
    .Select(r => r.ErrorMessage!);

  /// <summary>
  /// Total size of exported data across all components
  /// </summary>
  public long? TotalDataSizeBytes => Results
    .Where(r => r.DataSizeBytes.HasValue)
    .Select(r => r.DataSizeBytes!.Value)
    .DefaultIfEmpty(0)
    .Sum();

  /// <summary>
  /// Total number of files created across all components
  /// </summary>
  public int? TotalFileCount => Results
    .Where(r => r.FileCount.HasValue)
    .Select(r => r.FileCount!.Value)
    .DefaultIfEmpty(0)
    .Sum();

  /// <summary>
  /// When the export was completed
  /// </summary>
  public DateTime CompletedAt { get; init; } = DateTime.UtcNow;

  /// <summary>
  /// Create a successful export result
  /// </summary>
  public static ExportResult CreateSuccess(IReadOnlyList<ComponentExportResult> results)
  {
    return new ExportResult
    {
      Success = results.All(r => r.Success),
      Results = results
    };
  }

  /// <summary>
  /// Create a failed export result
  /// </summary>
  public static ExportResult CreateFailure(IReadOnlyList<ComponentExportResult> results)
  {
    return new ExportResult
    {
      Success = false,
      Results = results
    };
  }

  /// <summary>
  /// Aggregate multiple component results into a single export result
  /// </summary>
  public static ExportResult Aggregate(params ComponentExportResult[] results)
  {
    return Aggregate(results.AsEnumerable());
  }

  /// <summary>
  /// Aggregate multiple component results into a single export result
  /// </summary>
  public static ExportResult Aggregate(IEnumerable<ComponentExportResult> results)
  {
    var resultList = results.ToList().AsReadOnly();
    return new ExportResult
    {
      Success = resultList.All(r => r.Success),
      Results = resultList
    };
  }
}