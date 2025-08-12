using JasperFx.Events;
using Marten;
using Marten.Events;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Encapsulates event querying logic with optimizations for analytics exports
/// </summary>
public class EventQuery
{
  private readonly ILogger<EventQuery> _logger;
  
  public EventQuery(ILogger<EventQuery>? logger = null)
  {
    _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<EventQuery>.Instance;
  }

  /// <summary>
  /// Query events for a full export within a time range with pagination support
  /// </summary>
  public async Task<IReadOnlyList<IEvent>> QueryFullExportAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    long afterSequence,
    int batchSize = 10_000,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Querying full export from {From} to {To} after sequence {AfterSequence} with batch size {BatchSize}", 
      from, to, afterSequence, batchSize);

    var events = await session.Events
      .QueryAllRawEvents()
      .Where(e => e.Timestamp >= from && e.Timestamp < to && e.Sequence > afterSequence)
      .OrderBy(e => e.Sequence)
      .Take(batchSize)
      .ToListAsync(cancellationToken);

    _logger.LogDebug("Full export query returned {Count} events", events.Count);
    
    return events;
  }

  /// <summary>
  /// Query events for a full export within a time range (initial batch)
  /// </summary>
  public async Task<IReadOnlyList<IEvent>> QueryFullExportAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    int batchSize = 10_000,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Querying full export from {From} to {To} with batch size {BatchSize}", 
      from, to, batchSize);

    var events = await session.Events
      .QueryAllRawEvents()
      .Where(e => e.Timestamp >= from && e.Timestamp < to)
      .OrderBy(e => e.Sequence)
      .Take(batchSize)
      .ToListAsync(cancellationToken);

    _logger.LogInformation("Retrieved {EventCount} events for full export", events.Count);
    return events;
  }

  /// <summary>
  /// Query events for incremental export starting from a sequence number
  /// </summary>
  public async Task<IReadOnlyList<IEvent>> QueryIncrementalExportAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    long fromSequence,
    int batchSize = 10_000,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Querying incremental export from sequence {FromSequence} between {From} and {To}",
      fromSequence, from, to);

    var events = await session.Events
      .QueryAllRawEvents()
      .Where(e => e.Sequence > fromSequence && e.Timestamp >= from && e.Timestamp < to)
      .OrderBy(e => e.Sequence)
      .Take(batchSize)
      .ToListAsync(cancellationToken);

    _logger.LogInformation("Retrieved {EventCount} events for incremental export", events.Count);
    return events;
  }

  /// <summary>
  /// Query events in streaming fashion for large exports
  /// </summary>
  public async IAsyncEnumerable<IEvent> QueryEventsStreamingAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    long? fromSequence = null,
    int batchSize = 10_000,
    [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Starting streaming query from {From} to {To}, sequence {FromSequence}", 
      from, to, fromSequence);

    var currentSequence = fromSequence ?? 0;
    var totalProcessed = 0;

    while (!cancellationToken.IsCancellationRequested)
    {
      var batch = await session.Events
        .QueryAllRawEvents()
        .Where(e => e.Sequence > currentSequence && e.Timestamp >= from && e.Timestamp < to)
        .OrderBy(e => e.Sequence)
        .Take(batchSize)
        .ToListAsync(cancellationToken);

      if (batch.Count == 0)
        break;

      foreach (var @event in batch)
      {
        yield return @event;
        currentSequence = @event.Sequence;
        totalProcessed++;
      }

      _logger.LogDebug("Processed batch of {BatchSize} events, total: {TotalProcessed}", 
        batch.Count, totalProcessed);

      // Small delay to prevent overwhelming the database
      if (batch.Count == batchSize)
        await Task.Delay(10, cancellationToken);
    }

    _logger.LogInformation("Streaming query completed, total events: {TotalProcessed}", totalProcessed);
  }

  /// <summary>
  /// Get the maximum sequence number for a given time range
  /// </summary>
  public async Task<long?> GetMaxSequenceAsync(
    IQuerySession session,
    DateTimeOffset to,
    CancellationToken cancellationToken = default)
  {
    var maxSequence = await session.Events
      .QueryAllRawEvents()
      .Where(e => e.Timestamp < to)
      .OrderByDescending(e => e.Sequence)
      .Select(e => e.Sequence)
      .FirstOrDefaultAsync(cancellationToken);

    _logger.LogDebug("Max sequence for timestamp {To}: {MaxSequence}", to, maxSequence);
    return maxSequence == 0 ? null : maxSequence;
  }

  /// <summary>
  /// Query events by specific event types for filtering
  /// </summary>
  public async Task<IReadOnlyList<IEvent>> QueryEventsByTypesAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    IEnumerable<string> eventTypes,
    long? fromSequence = null,
    int batchSize = 10_000,
    CancellationToken cancellationToken = default)
  {
    var typeList = eventTypes.ToList();
    _logger.LogInformation("Querying events by types {EventTypes} from {From} to {To}", 
      string.Join(", ", typeList), from, to);

    var query = session.Events
      .QueryAllRawEvents()
      .Where(e => e.Timestamp >= from && e.Timestamp < to && typeList.Contains(e.EventTypeName));

    if (fromSequence.HasValue)
    {
      query = query.Where(e => e.Sequence > fromSequence.Value);
    }

    var events = await query
      .OrderBy(e => e.Sequence)
      .Take(batchSize)
      .ToListAsync(cancellationToken);

    _logger.LogInformation("Retrieved {EventCount} events for types {EventTypes}", 
      events.Count, string.Join(", ", typeList));
    
    return events;
  }

  /// <summary>
  /// Get event statistics for a time range
  /// </summary>
  public async Task<EventQueryStats> GetEventStatsAsync(
    IQuerySession session,
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken = default)
  {
    _logger.LogDebug("Gathering event statistics from {From} to {To}", from, to);

    // Marten doesn't support GroupBy, so fetch the data and group in memory
    var rawEvents = await session.Events
      .QueryAllRawEvents()
      .Where(e => e.Timestamp >= from && e.Timestamp < to)
      .Select(e => new { e.EventTypeName, e.Sequence, e.Timestamp })
      .ToListAsync(cancellationToken);

    var stats = rawEvents
      .GroupBy(e => e.EventTypeName)
      .Select(g => new EventTypeStats
      {
        EventType = g.Key,
        Count = g.Count(),
        MinSequence = g.Min(e => e.Sequence),
        MaxSequence = g.Max(e => e.Sequence),
        FirstTimestamp = g.Min(e => e.Timestamp),
        LastTimestamp = g.Max(e => e.Timestamp)
      })
      .ToList();

    var totalCount = stats.Sum(s => s.Count);
    var minSequence = stats.Any() ? stats.Min(s => s.MinSequence) : 0;
    var maxSequence = stats.Any() ? stats.Max(s => s.MaxSequence) : 0;

    return new EventQueryStats
    {
      TimeRange = (from, to),
      TotalEventCount = totalCount,
      EventTypeStats = stats.ToList(),
      SequenceRange = (minSequence, maxSequence)
    };
  }
}

/// <summary>
/// Statistics for event query operations
/// </summary>
public class EventQueryStats
{
  public (DateTimeOffset From, DateTimeOffset To) TimeRange { get; set; }
  public long TotalEventCount { get; set; }
  public (long Min, long Max) SequenceRange { get; set; }
  public List<EventTypeStats> EventTypeStats { get; set; } = new();
}

/// <summary>
/// Statistics for a specific event type
/// </summary>
public class EventTypeStats
{
  public string EventType { get; set; } = string.Empty;
  public long Count { get; set; }
  public long MinSequence { get; set; }
  public long MaxSequence { get; set; }
  public DateTimeOffset FirstTimestamp { get; set; }
  public DateTimeOffset LastTimestamp { get; set; }
}