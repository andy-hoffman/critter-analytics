using Critter.Analytics.Core.Exporters;

namespace Critter.Analytics.Core.Configuration;

/// <summary>
/// Configuration options for aggregate export behavior
/// </summary>
public class AggregateExportOptions
{
  /// <summary>
  /// Maximum depth for flattening nested objects
  /// </summary>
  public int MaxFlatteningDepth { get; set; } = 3;

  /// <summary>
  /// Properties to include in the export (if null, all properties are included)
  /// </summary>
  public List<string>? IncludeProperties { get; set; }

  /// <summary>
  /// Properties to exclude from the export
  /// </summary>
  public List<string>? ExcludeProperties { get; set; }

  /// <summary>
  /// Whether to include version metadata
  /// </summary>
  public bool IncludeVersionMetadata { get; set; } = true;

  /// <summary>
  /// Whether to include timestamp metadata
  /// </summary>
  public bool IncludeTimestampMetadata { get; set; } = true;

  /// <summary>
  /// Whether to include type hierarchy information
  /// </summary>
  public bool IncludeTypeHierarchy { get; set; } = false;

  /// <summary>
  /// Maximum number of items to expand in collections
  /// </summary>
  public int MaxCollectionItems { get; set; } = 100;

  /// <summary>
  /// Whether to export null values
  /// </summary>
  public bool IncludeNullValues { get; set; } = false;

  /// <summary>
  /// Custom timestamp property names to check
  /// </summary>
  public List<string> TimestampPropertyNames { get; set; } = new()
  {
    "LastModified",
    "ModifiedAt",
    "UpdatedAt",
    "Timestamp",
    "LastUpdated"
  };

  /// <summary>
  /// Type discovery options for automatic aggregate discovery
  /// </summary>
  public TypeDiscoveryOptions TypeDiscoveryOptions { get; set; } = new();

  /// <summary>
  /// Batch size for querying aggregates
  /// </summary>
  public int BatchSize { get; set; } = 10_000;

  /// <summary>
  /// Maximum number of parallel queries to run
  /// </summary>
  public int MaxParallelQueries { get; set; } = 3;

  /// <summary>
  /// Maximum memory usage in bytes for aggregate export
  /// </summary>
  public long MaxMemoryUsageBytes { get; set; } = 1024L * 1024 * 1024; // 1GB

  /// <summary>
  /// Whether to enable change tracking for aggregates
  /// </summary>
  public bool EnableChangeTracking { get; set; } = true;

  /// <summary>
  /// List of fields to track for changes
  /// </summary>
  public List<string> ChangeTrackingFields { get; set; } = new();

  /// <summary>
  /// Whether to enable deduplication of aggregates
  /// </summary>
  public bool EnableDeduplication { get; set; } = true;

  /// <summary>
  /// List of fields to use for deduplication
  /// </summary>
  public List<string> DeduplicationFields { get; set; } = new() { "Id" };

  /// <summary>
  /// Field name to use for schema version tracking
  /// </summary>
  public string SchemaVersionField { get; set; } = "SchemaVersion";

  /// <summary>
  /// List of aggregate types to include in the export
  /// </summary>
  public List<Type> IncludeTypes { get; set; } = new();

  /// <summary>
  /// List of aggregate types to exclude from the export
  /// </summary>
  public List<Type> ExcludeTypes { get; set; } = new();

  /// <summary>
  /// Schema evolution strategy for handling aggregate schema changes
  /// </summary>
  public SchemaEvolutionStrategy SchemaEvolutionStrategy { get; set; } = SchemaEvolutionStrategy.AddColumns;

  /// <summary>
  /// Whether to use compiled queries for better performance
  /// </summary>
  public bool UseCompiledQueries { get; set; } = true;

  /// <summary>
  /// Compression level for aggregate data export
  /// </summary>
  public int CompressionLevel { get; set; } = 6;

  /// <summary>
  /// Whether to enable parallel processing of aggregates
  /// </summary>
  public bool EnableParallelProcessing { get; set; } = true;

  /// <summary>
  /// Query timeout for aggregate queries
  /// </summary>
  public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromMinutes(5);

  /// <summary>
  /// Whether to enable compression for aggregate exports
  /// </summary>
  public bool EnableCompression { get; set; } = true;

  /// <summary>
  /// Whether to retain snapshots after export
  /// </summary>
  public bool RetainSnapshots { get; set; } = false;

  /// <summary>
  /// Number of days to retain snapshots
  /// </summary>
  public int SnapshotRetentionDays { get; set; } = 30;

  /// <summary>
  /// Maximum number of snapshots to keep per aggregate
  /// </summary>
  public int MaxSnapshotsPerAggregate { get; set; } = 10;

  /// <summary>
  /// Whether to enable partitioning of aggregate data
  /// </summary>
  public bool EnablePartitioning { get; set; } = true;

  /// <summary>
  /// Field name to use for partitioning
  /// </summary>
  public string PartitionField { get; set; } = "LastModified";

  /// <summary>
  /// Number of partitions per file
  /// </summary>
  public int PartitionsPerFile { get; set; } = 1;

  /// <summary>
  /// Whether to enable schema evolution
  /// </summary>
  public bool EnableSchemaEvolution { get; set; } = true;
}