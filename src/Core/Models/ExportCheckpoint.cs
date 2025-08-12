namespace Critter.Analytics.Core.Models;

/// <summary>
/// Tracks the state of export operations for resumability and incremental exports
/// </summary>
public class ExportCheckpoint : IEquatable<ExportCheckpoint>
{
  /// <summary>
  /// The name of the export schedule this checkpoint belongs to
  /// </summary>
  public required string ScheduleName { get; init; }

  /// <summary>
  /// The timestamp when this export was completed
  /// </summary>
  public required DateTimeOffset Timestamp { get; set; }

  /// <summary>
  /// The highest event sequence number processed in this export
  /// </summary>
  public required long EventSequence { get; set; }

  /// <summary>
  /// Count of records exported by data type
  /// </summary>
  public required Dictionary<string, long> RecordCounts { get; init; } = new();

  /// <summary>
  /// Current state of the export operation (InProgress, Completed, Failed)
  /// </summary>
  public string? State { get; set; }

  /// <summary>
  /// Unique identifier for this checkpoint
  /// </summary>
  public Guid Id { get; set; } = Guid.NewGuid();

  /// <summary>
  /// When this checkpoint was created
  /// </summary>
  public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

  public bool Equals(ExportCheckpoint? other)
  {
    if (ReferenceEquals(null, other)) return false;
    if (ReferenceEquals(this, other)) return true;
    return ScheduleName == other.ScheduleName &&
           Timestamp.Equals(other.Timestamp) &&
           EventSequence == other.EventSequence &&
           RecordCounts.SequenceEqual(other.RecordCounts);
  }

  public override bool Equals(object? obj)
  {
    if (ReferenceEquals(null, obj)) return false;
    if (ReferenceEquals(this, obj)) return true;
    if (obj.GetType() != GetType()) return false;
    return Equals((ExportCheckpoint)obj);
  }

  public override int GetHashCode()
  {
    return HashCode.Combine(ScheduleName, Timestamp, EventSequence, RecordCounts.Count);
  }

  public static bool operator ==(ExportCheckpoint? left, ExportCheckpoint? right)
  {
    return Equals(left, right);
  }

  public static bool operator !=(ExportCheckpoint? left, ExportCheckpoint? right)
  {
    return !Equals(left, right);
  }
}