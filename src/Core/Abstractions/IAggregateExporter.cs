using System.Runtime.CompilerServices;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Exports aggregate snapshots to analytical storage formats
/// </summary>
public interface IAggregateExporter
{
  /// <summary>
  /// Exports current snapshots of all aggregates of the specified type
  /// </summary>
  /// <typeparam name="T">The aggregate type to export</typeparam>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Result of the export operation</returns>
  Task<ComponentExportResult> ExportSnapshots<T>(
    CancellationToken cancellationToken = default) 
    where T : class;

  /// <summary>
  /// Exports aggregates that have changed within the specified time range
  /// </summary>
  /// <typeparam name="T">The aggregate type to export</typeparam>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Result of the export operation</returns>
  Task<ComponentExportResult> ExportChanged<T>(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default) 
    where T : class;

  /// <summary>
  /// Exports snapshots for multiple aggregate types
  /// </summary>
  /// <param name="aggregateTypes">Types of aggregates to export</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Results of the export operations</returns>
  Task<IReadOnlyList<ComponentExportResult>> ExportMultipleSnapshots(
    IEnumerable<Type> aggregateTypes, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Exports changed aggregates for multiple types within the specified time range
  /// </summary>
  /// <param name="aggregateTypes">Types of aggregates to export</param>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Results of the export operations</returns>
  Task<IReadOnlyList<ComponentExportResult>> ExportMultipleChanged(
    IEnumerable<Type> aggregateTypes, 
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Streams aggregate snapshots without loading all data into memory
  /// </summary>
  /// <typeparam name="T">The aggregate type to stream</typeparam>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Async enumerable of aggregate snapshots</returns>
  IAsyncEnumerable<T> StreamSnapshotsAsync<T>(
    CancellationToken cancellationToken = default) 
    where T : class;

  /// <summary>
  /// Streams aggregates that have changed within the specified time range
  /// </summary>
  /// <typeparam name="T">The aggregate type to stream</typeparam>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Async enumerable of changed aggregates</returns>
  IAsyncEnumerable<T> StreamChangedAsync<T>(
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken = default) 
    where T : class;
}