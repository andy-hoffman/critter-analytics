using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Tracking;

/// <summary>
/// Since ExportCheckpoint is stored as a document in Marten rather than events,
/// we don't need complex projections. The checkpoints are stored directly 
/// as documents and can be queried directly by the MartenExportStateTracker.
/// 
/// This class serves as documentation for how checkpoints are handled in Marten.
/// The actual storage and querying is done through the document store directly.
/// </summary>
public static class ExportCheckpointProjection
{
  /// <summary>
  /// Configuration method for setting up ExportCheckpoint document mappings in Marten
  /// </summary>
  public static void ConfigureCheckpointDocuments(Marten.StoreOptions options)
  {
    // Configure ExportCheckpoint as a document
    options.Schema.For<ExportCheckpoint>()
      .Index(x => x.ScheduleName) // Index for fast lookups by schedule
      .Index(x => x.Timestamp);   // Index for timestamp ordering
    
    // Configure LatestExportCheckpoint if using the summary view
    options.Schema.For<LatestExportCheckpoint>()
      .Index(x => x.ScheduleName)
      .Index(x => x.LastModified);
  }
}

/// <summary>
/// Represents the latest checkpoint for a schedule with additional metadata
/// </summary>
public class LatestExportCheckpoint
{
  public string Id { get; set; } = string.Empty;
  public string ScheduleName { get; set; } = string.Empty;
  public DateTime Timestamp { get; set; }
  public long EventSequence { get; set; }
  public Dictionary<string, int> RecordCounts { get; set; } = new();
  public DateTime LastModified { get; set; }
  
  /// <summary>
  /// Calculate how long ago this checkpoint was created
  /// </summary>
  public TimeSpan Age => DateTime.UtcNow - Timestamp;
  
  /// <summary>
  /// Check if this checkpoint is stale based on a threshold
  /// </summary>
  public bool IsStale(TimeSpan threshold) => Age > threshold;
  
  /// <summary>
  /// Get total records exported in this checkpoint
  /// </summary>
  public int TotalRecords => RecordCounts.Values.Sum();
}