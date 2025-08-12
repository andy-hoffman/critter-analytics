using System.Runtime.CompilerServices;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Exports event streams to analytical storage formats
/// </summary>
public interface IEventStreamExporter
{
  /// <summary>
  /// Performs a full export of all events within the specified time range
  /// </summary>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Result of the export operation</returns>
  Task<ComponentExportResult> ExportFull(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Performs an incremental export of events since the specified sequence number
  /// </summary>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="fromSequence">Starting sequence number (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Result of the export operation</returns>
  Task<ComponentExportResult> ExportIncremental(
    DateTimeOffset from, 
    DateTimeOffset to, 
    long fromSequence, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Streams events for the specified time range without loading all data into memory
  /// </summary>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Async enumerable of events</returns>
  IAsyncEnumerable<EventRecord> StreamEventsAsync(
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Streams events incrementally since the specified sequence number
  /// </summary>
  /// <param name="from">Start timestamp (inclusive)</param>
  /// <param name="to">End timestamp (exclusive)</param>
  /// <param name="fromSequence">Starting sequence number (exclusive)</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Async enumerable of events</returns>
  IAsyncEnumerable<EventRecord> StreamEventsIncrementalAsync(
    DateTimeOffset from,
    DateTimeOffset to, 
    long fromSequence,
    CancellationToken cancellationToken = default);
}