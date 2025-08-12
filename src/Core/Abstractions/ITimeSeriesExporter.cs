using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Exports time-series metrics to analytical storage formats
/// </summary>
public interface ITimeSeriesExporter
{
  /// <summary>
  /// Exports time-series metrics of the specified type within the given time range
  /// </summary>
  /// <typeparam name="T">The metrics type to export</typeparam>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Result of the export operation</returns>
  Task<ComponentExportResult> ExportMetrics<T>(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default) 
    where T : class;

  /// <summary>
  /// Exports metrics for multiple time-series types
  /// </summary>
  /// <param name="metricsTypes">Types of metrics to export</param>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Results of the export operations</returns>
  Task<IReadOnlyList<ComponentExportResult>> ExportMultipleMetrics(
    IEnumerable<Type> metricsTypes, 
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Exports the latest available metrics for all configured types
  /// </summary>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Results of the export operations</returns>
  Task<IReadOnlyList<ComponentExportResult>> ExportLatestMetrics(
    CancellationToken cancellationToken = default);
}