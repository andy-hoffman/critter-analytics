using System.ComponentModel;
using System.Runtime.CompilerServices;
using Critter.Analytics.Core.Models;
using Parquet;

namespace Critter.Analytics.Core.Writers;

/// <summary>
/// Interface for writing data to Parquet files with optimization and partitioning support
/// </summary>
public interface IParquetWriter : IDisposable
{
  /// <summary>
  /// Write a collection of records to a partitioned Parquet file
  /// </summary>
  /// <typeparam name="T">The type of records to write</typeparam>
  /// <param name="records">Collection of records to write</param>
  /// <param name="partitionInfo">Partition information for determining file path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Path to the written Parquet file</returns>
  Task<string> WriteAsync<T>(
    IEnumerable<T> records, 
    PartitionInfo partitionInfo, 
    CancellationToken cancellationToken = default) where T : class;

  /// <summary>
  /// Write records with custom configuration
  /// </summary>
  /// <typeparam name="T">The type of records to write</typeparam>
  /// <param name="records">Collection of records to write</param>
  /// <param name="partitionInfo">Partition information for determining file path</param>
  /// <param name="options">Custom options for writing</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Path to the written Parquet file</returns>
  Task<string> WriteAsync<T>(
    IEnumerable<T> records, 
    PartitionInfo partitionInfo, 
    ParquetWriteOptions? options, 
    CancellationToken cancellationToken = default) where T : class;

  /// <summary>
  /// Write a batch of buffered events to multiple Parquet files
  /// </summary>
  /// <param name="events">Collection of buffered events to write</param>
  /// <param name="partitionPath">Base partition path for the files</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>List of paths to the written Parquet files</returns>
  Task<List<string>> WriteBatchAsync(
    IEnumerable<BufferedEvent> events,
    string partitionPath,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Flush all buffered data to storage and close active writers
  /// </summary>
  /// <param name="cancellationToken">Cancellation token</param>
  Task FlushAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Get current buffer statistics
  /// </summary>
  ParquetWriterStats GetStats();

  /// <summary>
  /// Configure compression settings for new files
  /// </summary>
  /// <param name="settings">Compression settings to apply</param>
  void ConfigureCompression(CompressionSettings settings);

  /// <summary>
  /// Streams data to Parquet file without loading all records into memory
  /// </summary>
  /// <typeparam name="T">The type of records to write</typeparam>
  /// <param name="records">Async enumerable of records to stream</param>
  /// <param name="partitionInfo">Partition information for determining file path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Path to the written Parquet file</returns>
  Task<string> WriteStreamAsync<T>(
    IAsyncEnumerable<T> records,
    PartitionInfo partitionInfo,
    CancellationToken cancellationToken = default) where T : class;

  /// <summary>
  /// Streams data to Parquet file with custom options
  /// </summary>
  /// <typeparam name="T">The type of records to write</typeparam>
  /// <param name="records">Async enumerable of records to stream</param>
  /// <param name="partitionInfo">Partition information for determining file path</param>
  /// <param name="options">Custom options for writing</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Path to the written Parquet file</returns>
  Task<string> WriteStreamAsync<T>(
    IAsyncEnumerable<T> records,
    PartitionInfo partitionInfo,
    ParquetWriteOptions? options,
    CancellationToken cancellationToken = default) where T : class;
}

/// <summary>
/// Partition information for determining file paths and structure
/// </summary>
public class PartitionInfo
{
  public required string EventType { get; init; }
  public required DateTimeOffset Timestamp { get; init; }
  public Dictionary<string, string> CustomPartitions { get; init; } = new();
  public string? FilePrefix { get; init; }
  public string? FileSuffix { get; init; }
}

/// <summary>
/// Options for writing Parquet files
/// </summary>
public class ParquetWriteOptions
{
  /// <summary>
  /// Compression algorithm to use
  /// </summary>
  public CompressionAlgorithm Compression { get; init; } = CompressionAlgorithm.Snappy;

  /// <summary>
  /// Custom column mappings
  /// </summary>
  public Dictionary<string, string> ColumnMappings { get; init; } = new();

  /// <summary>
  /// Whether to serialize enums as strings
  /// </summary>
  public bool SerializeEnumsAsStrings { get; init; } = true;
}

/// <summary>
/// Statistics about the Parquet writer's current state
/// </summary>
public class ParquetWriterStats
{
  public int ActiveWriters { get; init; }
  public long TotalRecordsBuffered { get; init; }
  public long TotalMemoryUsed { get; init; }
  public int FilesWritten { get; init; }
  public long TotalBytesWritten { get; init; }
  public Dictionary<string, long> PartitionRecordCounts { get; init; } = new();
  public Dictionary<string, CompressionStats> CompressionStats { get; init; } = new();
}

/// <summary>
/// Compression statistics for a specific compression algorithm
/// </summary>
public class CompressionStats
{
  public string Algorithm { get; init; } = string.Empty;
  public long UncompressedBytes { get; init; }
  public long CompressedBytes { get; init; }
  public double CompressionRatio => UncompressedBytes == 0 ? 0 : (double)CompressedBytes / UncompressedBytes;
  public TimeSpan TotalCompressionTime { get; init; }
}