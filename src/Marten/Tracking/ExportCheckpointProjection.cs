using Marten.Events.Aggregation;
using Marten.Events.Projections;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Marten.Tracking;

/// <summary>
/// Marten projection for tracking export checkpoints and their state changes
/// </summary>
public class ExportCheckpointProjection : SingleStreamProjection<ExportCheckpointAggregate, Guid>
{
  public ExportCheckpointProjection()
  {
    // Project checkpoint saved events
    ProjectEvent<CheckpointSavedEvent>((aggregate, @event) =>
    {
      aggregate.Id = @event.CheckpointId;
      aggregate.ScheduleName = @event.ScheduleName;
      aggregate.LastCheckpoint = @event.Checkpoint;
      aggregate.CheckpointHistory.Add(@event.Checkpoint);
      aggregate.LastModified = @event.Timestamp;
      aggregate.TotalExports++;
      aggregate.TotalRecordsExported += @event.Checkpoint.RecordCounts.Values.Sum();
    });

    // Project checkpoint compacted events  
    ProjectEvent<CheckpointCompactedEvent>((aggregate, @event) =>
    {
      aggregate.CheckpointHistory = aggregate.CheckpointHistory
        .OrderByDescending(c => c.Timestamp)
        .Take(@event.RetainedCount)
        .ToList();
      aggregate.LastCompacted = @event.Timestamp;
    });

    // Project export failure events
    ProjectEvent<ExportFailedEvent>((aggregate, @event) =>
    {
      aggregate.FailureCount++;
      aggregate.LastFailure = @event.Timestamp;
      aggregate.LastFailureReason = @event.Reason;
    });
  }
}

/// <summary>
/// Aggregate for tracking checkpoint state over time
/// </summary>
public class ExportCheckpointAggregate
{
  public Guid Id { get; set; }
  public string ScheduleName { get; set; } = string.Empty;
  public ExportCheckpoint? LastCheckpoint { get; set; }
  public List<ExportCheckpoint> CheckpointHistory { get; set; } = new();
  public DateTimeOffset LastModified { get; set; }
  public DateTimeOffset? LastCompacted { get; set; }
  public long TotalExports { get; set; }
  public long TotalRecordsExported { get; set; }
  public int FailureCount { get; set; }
  public DateTimeOffset? LastFailure { get; set; }
  public string? LastFailureReason { get; set; }

  /// <summary>
  /// Calculate average records per export
  /// </summary>
  public double AverageRecordsPerExport => 
    TotalExports > 0 ? (double)TotalRecordsExported / TotalExports : 0;

  /// <summary>
  /// Calculate success rate
  /// </summary>
  public double SuccessRate =>
    TotalExports > 0 ? (double)(TotalExports - FailureCount) / TotalExports * 100 : 0;

  /// <summary>
  /// Get export frequency based on checkpoint history
  /// </summary>
  public TimeSpan? GetAverageExportInterval()
  {
    if (CheckpointHistory.Count < 2)
      return null;

    var sorted = CheckpointHistory.OrderBy(c => c.Timestamp).ToList();
    var intervals = new List<TimeSpan>();

    for (int i = 1; i < sorted.Count; i++)
    {
      intervals.Add(sorted[i].Timestamp - sorted[i - 1].Timestamp);
    }

    if (intervals.Any())
    {
      var averageTicks = (long)intervals.Average(i => i.Ticks);
      return new TimeSpan(averageTicks);
    }

    return null;
  }
}

/// <summary>
/// Event raised when a checkpoint is saved
/// </summary>
public record CheckpointSavedEvent(
  Guid CheckpointId,
  string ScheduleName,
  ExportCheckpoint Checkpoint,
  DateTimeOffset Timestamp);

/// <summary>
/// Event raised when checkpoints are compacted
/// </summary>
public record CheckpointCompactedEvent(
  string ScheduleName,
  int RetainedCount,
  int RemovedCount,
  DateTimeOffset Timestamp);

/// <summary>
/// Event raised when an export fails
/// </summary>
public record ExportFailedEvent(
  string ScheduleName,
  string Reason,
  DateTimeOffset Timestamp);