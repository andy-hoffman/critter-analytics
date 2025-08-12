using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Models;

public class ComponentExportResultTests
{
  [Fact]
  public void CreateSuccess_SetsCorrectProperties()
  {
    // Arrange
    var type = "EventStreams";
    var recordCount = 1000L;
    var duration = TimeSpan.FromMinutes(5);
    var lastSequence = 12345L;

    // Act
    var result = ComponentExportResult.CreateSuccess(type, recordCount, duration, lastSequence);

    // Assert
    Assert.Equal(type, result.Type);
    Assert.True(result.Success);
    Assert.Equal(recordCount, result.RecordCount);
    Assert.Equal(duration, result.Duration);
    Assert.Equal(lastSequence, result.LastSequence);
    Assert.Null(result.ErrorMessage);
    Assert.Null(result.Exception);
  }

  [Fact]
  public void CreateSuccess_WithoutLastSequence_SetsToNull()
  {
    // Arrange
    var type = "Aggregates";
    var recordCount = 500L;
    var duration = TimeSpan.FromMinutes(2);

    // Act
    var result = ComponentExportResult.CreateSuccess(type, recordCount, duration);

    // Assert
    Assert.Equal(type, result.Type);
    Assert.True(result.Success);
    Assert.Equal(recordCount, result.RecordCount);
    Assert.Equal(duration, result.Duration);
    Assert.Null(result.LastSequence);
  }

  [Fact]
  public void CreateFailure_SetsCorrectProperties()
  {
    // Arrange
    var type = "TimeSeries";
    var duration = TimeSpan.FromSeconds(30);
    var errorMessage = "Database connection failed";
    var exception = new InvalidOperationException("Test exception");

    // Act
    var result = ComponentExportResult.CreateFailure(type, duration, errorMessage, exception);

    // Assert
    Assert.Equal(type, result.Type);
    Assert.False(result.Success);
    Assert.Equal(0, result.RecordCount);
    Assert.Equal(duration, result.Duration);
    Assert.Equal(errorMessage, result.ErrorMessage);
    Assert.Same(exception, result.Exception);
  }

  [Fact]
  public void CreateFailure_WithoutException_SetsToNull()
  {
    // Arrange
    var type = "TimeSeries";
    var duration = TimeSpan.FromSeconds(30);
    var errorMessage = "Timeout occurred";

    // Act
    var result = ComponentExportResult.CreateFailure(type, duration, errorMessage);

    // Assert
    Assert.Equal(type, result.Type);
    Assert.False(result.Success);
    Assert.Equal(errorMessage, result.ErrorMessage);
    Assert.Null(result.Exception);
  }

  [Fact]
  public void Metadata_CanStoreAdditionalInformation()
  {
    // Arrange
    var result = new ComponentExportResult
    {
      Type = "Events",
      Success = true,
      RecordCount = 100,
      Duration = TimeSpan.FromMinutes(1)
    };

    // Act
    result.Metadata["CompressionRatio"] = 0.85;
    result.Metadata["PartitionCount"] = 5;
    result.Metadata["CustomInfo"] = "test-value";

    // Assert
    Assert.Equal(3, result.Metadata.Count);
    Assert.Equal(0.85, result.Metadata["CompressionRatio"]);
    Assert.Equal(5, result.Metadata["PartitionCount"]);
    Assert.Equal("test-value", result.Metadata["CustomInfo"]);
  }

  [Fact]
  public void OptionalProperties_CanBeSet()
  {
    // Arrange
    var result = new ComponentExportResult
    {
      Type = "Events",
      Success = true,
      RecordCount = 100,
      Duration = TimeSpan.FromMinutes(1),
      DataSizeBytes = 1024 * 1024, // 1MB
      FileCount = 3
    };

    // Assert
    Assert.Equal(1024 * 1024, result.DataSizeBytes);
    Assert.Equal(3, result.FileCount);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  [InlineData(1000000)]
  public void RecordCount_AcceptsValidValues(long recordCount)
  {
    // Arrange & Act
    var result = ComponentExportResult.CreateSuccess("Test", recordCount, TimeSpan.FromSeconds(1));

    // Assert
    Assert.Equal(recordCount, result.RecordCount);
  }

  [Fact]
  public void Duration_CanBeZero()
  {
    // Arrange & Act
    var result = ComponentExportResult.CreateSuccess("Test", 0, TimeSpan.Zero);

    // Assert
    Assert.Equal(TimeSpan.Zero, result.Duration);
  }
}