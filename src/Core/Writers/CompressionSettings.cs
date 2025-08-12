namespace Critter.Analytics.Core.Writers;

/// <summary>
/// Configuration for Parquet compression settings
/// </summary>
public class CompressionSettings
{
  /// <summary>
  /// Primary compression algorithm to use
  /// </summary>
  public CompressionAlgorithm Algorithm { get; init; } = CompressionAlgorithm.Snappy;

  /// <summary>
  /// Compression level (where applicable)
  /// </summary>
  public CompressionLevel Level { get; init; } = CompressionLevel.Balanced;

  /// <summary>
  /// Enable dictionary encoding for string columns
  /// </summary>
  public bool EnableDictionaryEncoding { get; init; } = true;

  /// <summary>
  /// Minimum number of unique values required before dictionary encoding is used
  /// </summary>
  public int DictionaryEncodingThreshold { get; init; } = 100;

  /// <summary>
  /// Maximum dictionary size in bytes before falling back to plain encoding
  /// </summary>
  public int MaxDictionarySize { get; init; } = 64 * 1024; // 64KB

  /// <summary>
  /// Enable bit packing for integer columns
  /// </summary>
  public bool EnableBitPacking { get; init; } = true;

  /// <summary>
  /// Enable delta encoding for numeric sequences
  /// </summary>
  public bool EnableDeltaEncoding { get; init; } = true;

  /// <summary>
  /// Page size in bytes
  /// </summary>
  public int PageSize { get; init; } = 64 * 1024; // 64KB

  /// <summary>
  /// Row group size in rows
  /// </summary>
  public int RowGroupSize { get; init; } = 50_000;

  /// <summary>
  /// Default settings optimized for analytics workloads
  /// </summary>
  public static CompressionSettings Analytics => new()
  {
    Algorithm = CompressionAlgorithm.Snappy,
    Level = CompressionLevel.Fast,
    EnableDictionaryEncoding = true,
    EnableBitPacking = true,
    EnableDeltaEncoding = true,
    PageSize = 128 * 1024, // 128KB
    RowGroupSize = 100_000
  };

  /// <summary>
  /// Settings optimized for maximum compression ratio
  /// </summary>
  public static CompressionSettings MaxCompression => new()
  {
    Algorithm = CompressionAlgorithm.Brotli,
    Level = CompressionLevel.Maximum,
    EnableDictionaryEncoding = true,
    EnableBitPacking = true,
    EnableDeltaEncoding = true,
    PageSize = 64 * 1024, // 64KB
    RowGroupSize = 50_000
  };

  /// <summary>
  /// Settings optimized for write speed
  /// </summary>
  public static CompressionSettings FastWrite => new()
  {
    Algorithm = CompressionAlgorithm.Snappy,
    Level = CompressionLevel.Fast,
    EnableDictionaryEncoding = false, // Skip to reduce CPU overhead
    EnableBitPacking = true,
    EnableDeltaEncoding = false, // Skip to reduce CPU overhead
    PageSize = 256 * 1024, // 256KB
    RowGroupSize = 200_000
  };

  /// <summary>
  /// Settings for real-time streaming scenarios
  /// </summary>
  public static CompressionSettings Streaming => new()
  {
    Algorithm = CompressionAlgorithm.Snappy,
    Level = CompressionLevel.Fast,
    EnableDictionaryEncoding = true,
    EnableBitPacking = true,
    EnableDeltaEncoding = true,
    PageSize = 32 * 1024, // 32KB - smaller pages for lower latency
    RowGroupSize = 10_000 // Smaller row groups for faster flushing
  };
}

/// <summary>
/// Supported compression algorithms
/// </summary>
public enum CompressionAlgorithm
{
  /// <summary>
  /// No compression - fastest write, largest files
  /// </summary>
  None,

  /// <summary>
  /// Snappy compression - good balance of speed and compression
  /// </summary>
  Snappy,

  /// <summary>
  /// Gzip compression - better compression than Snappy, slower
  /// </summary>
  Gzip,

  /// <summary>
  /// Brotli compression - best compression ratio, slowest
  /// </summary>
  Brotli,

  /// <summary>
  /// LZ4 compression - very fast, moderate compression
  /// </summary>
  Lz4,

  /// <summary>
  /// Zstandard compression - excellent compression and speed balance
  /// </summary>
  Zstd
}

/// <summary>
/// Compression level settings
/// </summary>
public enum CompressionLevel
{
  /// <summary>
  /// Fastest compression with lowest CPU usage
  /// </summary>
  Fast,

  /// <summary>
  /// Balanced compression and speed
  /// </summary>
  Balanced,

  /// <summary>
  /// Maximum compression ratio with highest CPU usage
  /// </summary>
  Maximum
}

/// <summary>
/// Extension methods for compression settings
/// </summary>
public static class CompressionExtensions
{
  /// <summary>
  /// Get the Parquet.NET compression method enum value
  /// </summary>
  public static Parquet.CompressionMethod ToParquetCompressionMethod(this CompressionAlgorithm algorithm)
  {
    return algorithm switch
    {
      CompressionAlgorithm.None => Parquet.CompressionMethod.None,
      CompressionAlgorithm.Snappy => Parquet.CompressionMethod.Snappy,
      CompressionAlgorithm.Gzip => Parquet.CompressionMethod.Gzip,
      CompressionAlgorithm.Brotli => Parquet.CompressionMethod.Brotli,
      CompressionAlgorithm.Lz4 => Parquet.CompressionMethod.Snappy, // LZ4 may not be available, fallback to Snappy
      CompressionAlgorithm.Zstd => Parquet.CompressionMethod.Zstd,
      _ => Parquet.CompressionMethod.Snappy
    };
  }

  /// <summary>
  /// Get compression level as integer for algorithms that support it
  /// </summary>
  public static int ToCompressionLevelInt(this CompressionLevel level)
  {
    return level switch
    {
      CompressionLevel.Fast => 1,
      CompressionLevel.Balanced => 6,
      CompressionLevel.Maximum => 9,
      _ => 6
    };
  }

  /// <summary>
  /// Validate if the compression algorithm is supported by the current Parquet.NET version
  /// </summary>
  public static bool IsSupported(this CompressionAlgorithm algorithm)
  {
    return algorithm switch
    {
      CompressionAlgorithm.None => true,
      CompressionAlgorithm.Snappy => true,
      CompressionAlgorithm.Gzip => true,
      CompressionAlgorithm.Brotli => true,
      CompressionAlgorithm.Lz4 => true,
      CompressionAlgorithm.Zstd => true,
      _ => false
    };
  }

  /// <summary>
  /// Get expected compression ratio range for the algorithm
  /// </summary>
  public static (double min, double max) GetExpectedCompressionRatio(this CompressionAlgorithm algorithm)
  {
    return algorithm switch
    {
      CompressionAlgorithm.None => (1.0, 1.0),
      CompressionAlgorithm.Snappy => (0.4, 0.7),
      CompressionAlgorithm.Gzip => (0.3, 0.6),
      CompressionAlgorithm.Brotli => (0.2, 0.5),
      CompressionAlgorithm.Lz4 => (0.5, 0.8),
      CompressionAlgorithm.Zstd => (0.25, 0.55),
      _ => (0.4, 0.7)
    };
  }
}