using Critter.Analytics.Core.Writers;
using Parquet;
using Xunit;

namespace Critter.Analytics.UnitTests.Writers;

public class CompressionSettingsTests
{
  [Fact]
  public void CompressionSettings_Analytics_HasCorrectDefaults()
  {
    // Act
    var settings = CompressionSettings.Analytics;

    // Assert
    Assert.Equal(CompressionAlgorithm.Snappy, settings.Algorithm);
    Assert.Equal(CompressionLevel.Fast, settings.Level);
    Assert.True(settings.EnableDictionaryEncoding);
    Assert.True(settings.EnableBitPacking);
    Assert.True(settings.EnableDeltaEncoding);
    Assert.Equal(128 * 1024, settings.PageSize);
    Assert.Equal(100_000, settings.RowGroupSize);
  }

  [Fact]
  public void CompressionSettings_MaxCompression_HasCorrectDefaults()
  {
    // Act
    var settings = CompressionSettings.MaxCompression;

    // Assert
    Assert.Equal(CompressionAlgorithm.Brotli, settings.Algorithm);
    Assert.Equal(CompressionLevel.Maximum, settings.Level);
    Assert.True(settings.EnableDictionaryEncoding);
    Assert.True(settings.EnableBitPacking);
    Assert.True(settings.EnableDeltaEncoding);
  }

  [Fact]
  public void CompressionSettings_FastWrite_HasCorrectDefaults()
  {
    // Act
    var settings = CompressionSettings.FastWrite;

    // Assert
    Assert.Equal(CompressionAlgorithm.Snappy, settings.Algorithm);
    Assert.Equal(CompressionLevel.Fast, settings.Level);
    Assert.False(settings.EnableDictionaryEncoding); // Disabled for speed
    Assert.True(settings.EnableBitPacking);
    Assert.False(settings.EnableDeltaEncoding); // Disabled for speed
  }

  [Fact]
  public void CompressionSettings_Streaming_HasCorrectDefaults()
  {
    // Act
    var settings = CompressionSettings.Streaming;

    // Assert
    Assert.Equal(CompressionAlgorithm.Snappy, settings.Algorithm);
    Assert.Equal(CompressionLevel.Fast, settings.Level);
    Assert.Equal(32 * 1024, settings.PageSize); // Smaller for lower latency
    Assert.Equal(10_000, settings.RowGroupSize); // Smaller for faster flushing
  }

  [Theory]
  [InlineData(CompressionAlgorithm.None, CompressionMethod.None)]
  [InlineData(CompressionAlgorithm.Snappy, CompressionMethod.Snappy)]
  [InlineData(CompressionAlgorithm.Gzip, CompressionMethod.Gzip)]
  [InlineData(CompressionAlgorithm.Brotli, CompressionMethod.Brotli)]
  [InlineData(CompressionAlgorithm.Zstd, CompressionMethod.Zstd)]
  public void ToParquetCompressionMethod_MapsCorrectly(CompressionAlgorithm algorithm, CompressionMethod expected)
  {
    // Act
    var result = algorithm.ToParquetCompressionMethod();

    // Assert
    Assert.Equal(expected, result);
  }

  [Fact]
  public void ToParquetCompressionMethod_Lz4_FallsBackToSnappy()
  {
    // Act
    var result = CompressionAlgorithm.Lz4.ToParquetCompressionMethod();

    // Assert - LZ4 falls back to Snappy in this version
    Assert.Equal(CompressionMethod.Snappy, result);
  }

  [Theory]
  [InlineData(CompressionLevel.Fast, 1)]
  [InlineData(CompressionLevel.Balanced, 6)]
  [InlineData(CompressionLevel.Maximum, 9)]
  public void ToCompressionLevelInt_ReturnsCorrectValue(CompressionLevel level, int expected)
  {
    // Act
    var result = level.ToCompressionLevelInt();

    // Assert
    Assert.Equal(expected, result);
  }

  [Theory]
  [InlineData(CompressionAlgorithm.None)]
  [InlineData(CompressionAlgorithm.Snappy)]
  [InlineData(CompressionAlgorithm.Gzip)]
  [InlineData(CompressionAlgorithm.Brotli)]
  [InlineData(CompressionAlgorithm.Lz4)]
  [InlineData(CompressionAlgorithm.Zstd)]
  public void IsSupported_AllAlgorithms_ReturnsTrue(CompressionAlgorithm algorithm)
  {
    // Act
    var result = algorithm.IsSupported();

    // Assert
    Assert.True(result);
  }

  [Theory]
  [InlineData(CompressionAlgorithm.None, 1.0, 1.0)]
  [InlineData(CompressionAlgorithm.Snappy, 0.4, 0.7)]
  [InlineData(CompressionAlgorithm.Gzip, 0.3, 0.6)]
  [InlineData(CompressionAlgorithm.Brotli, 0.2, 0.5)]
  [InlineData(CompressionAlgorithm.Lz4, 0.5, 0.8)]
  [InlineData(CompressionAlgorithm.Zstd, 0.25, 0.55)]
  public void GetExpectedCompressionRatio_ReturnsExpectedRange(
    CompressionAlgorithm algorithm, 
    double expectedMin, 
    double expectedMax)
  {
    // Act
    var (min, max) = algorithm.GetExpectedCompressionRatio();

    // Assert
    Assert.Equal(expectedMin, min);
    Assert.Equal(expectedMax, max);
  }

  [Fact]
  public void CompressionSettings_DefaultValues_AreReasonable()
  {
    // Arrange
    var settings = new CompressionSettings();

    // Assert
    Assert.Equal(CompressionAlgorithm.Snappy, settings.Algorithm);
    Assert.Equal(CompressionLevel.Balanced, settings.Level);
    Assert.True(settings.EnableDictionaryEncoding);
    Assert.Equal(100, settings.DictionaryEncodingThreshold);
    Assert.Equal(64 * 1024, settings.MaxDictionarySize);
    Assert.True(settings.EnableBitPacking);
    Assert.True(settings.EnableDeltaEncoding);
    Assert.Equal(64 * 1024, settings.PageSize);
    Assert.Equal(50_000, settings.RowGroupSize);
  }

  [Fact]
  public void CompressionSettings_CanBeCustomized()
  {
    // Act
    var settings = new CompressionSettings
    {
      Algorithm = CompressionAlgorithm.Gzip,
      Level = CompressionLevel.Maximum,
      EnableDictionaryEncoding = false,
      DictionaryEncodingThreshold = 500,
      MaxDictionarySize = 128 * 1024,
      EnableBitPacking = false,
      EnableDeltaEncoding = false,
      PageSize = 32 * 1024,
      RowGroupSize = 25_000
    };

    // Assert
    Assert.Equal(CompressionAlgorithm.Gzip, settings.Algorithm);
    Assert.Equal(CompressionLevel.Maximum, settings.Level);
    Assert.False(settings.EnableDictionaryEncoding);
    Assert.Equal(500, settings.DictionaryEncodingThreshold);
    Assert.Equal(128 * 1024, settings.MaxDictionarySize);
    Assert.False(settings.EnableBitPacking);
    Assert.False(settings.EnableDeltaEncoding);
    Assert.Equal(32 * 1024, settings.PageSize);
    Assert.Equal(25_000, settings.RowGroupSize);
  }
}