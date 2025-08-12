using Microsoft.Extensions.Logging.Abstractions;
using Critter.Analytics.Core.Exporters;
using Xunit;

namespace Critter.Analytics.UnitTests.Exporters;

public class EventStreamExporterTests
{
  [Fact]
  public void EventStreamExportOptions_DefaultValues_AreCorrect()
  {
    // Arrange & Act
    var options = new EventStreamExportOptions();

    // Assert
    Assert.Equal(10_000, options.BatchSize);
    Assert.Equal(TimeSpan.FromMinutes(5), options.QueryTimeout);
    Assert.True(options.EnableDeduplication);
    Assert.True(options.EnableBackpressure);
    Assert.Equal(TimeSpan.FromMilliseconds(100), options.BackpressureDelay);
    Assert.Equal(3, options.MaxConcurrentWrites);
    Assert.False(options.ValidateDataIntegrity);
    Assert.Null(options.ProgressCallback);
  }

  [Theory]
  [InlineData(1000)]
  [InlineData(5000)]
  [InlineData(50000)]
  public void EventStreamExportOptions_BatchSize_CanBeSet(int batchSize)
  {
    // Arrange & Act
    var options = new EventStreamExportOptions { BatchSize = batchSize };

    // Assert
    Assert.Equal(batchSize, options.BatchSize);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void EventStreamExportOptions_EnableDeduplication_CanBeSet(bool enabled)
  {
    // Arrange & Act
    var options = new EventStreamExportOptions { EnableDeduplication = enabled };

    // Assert
    Assert.Equal(enabled, options.EnableDeduplication);
  }

  [Fact]
  public void EventStreamExportOptions_QueryTimeout_CanBeSet()
  {
    // Arrange
    var timeout = TimeSpan.FromMinutes(10);

    // Act
    var options = new EventStreamExportOptions { QueryTimeout = timeout };

    // Assert
    Assert.Equal(timeout, options.QueryTimeout);
  }

  [Fact]
  public void EventStreamExportOptions_ProgressCallback_CanBeSet()
  {
    // Arrange
    var callbackInvoked = false;
    Action<ExportProgress> callback = progress => callbackInvoked = true;

    // Act
    var options = new EventStreamExportOptions { ProgressCallback = callback };
    options.ProgressCallback?.Invoke(new ExportProgress { ProcessedEvents = 1 });

    // Assert
    Assert.NotNull(options.ProgressCallback);
    Assert.True(callbackInvoked);
  }

  [Fact]
  public void ExportProgress_ProgressPercentage_CalculatesCorrectly()
  {
    // Arrange & Act
    var progress = new ExportProgress
    {
      ProcessedEvents = 25,
      TotalEstimatedEvents = 100
    };

    // Assert
    Assert.Equal(25.0, progress.ProgressPercentage);
  }

  [Fact]
  public void ExportProgress_ProgressPercentage_WithNoTotal_ReturnsNull()
  {
    // Arrange & Act
    var progress = new ExportProgress
    {
      ProcessedEvents = 25,
      TotalEstimatedEvents = null
    };

    // Assert
    Assert.Null(progress.ProgressPercentage);
  }

  [Fact]
  public void ExportProgress_ProgressPercentage_WithZeroTotal_ReturnsNull()
  {
    // Arrange & Act
    var progress = new ExportProgress
    {
      ProcessedEvents = 25,
      TotalEstimatedEvents = 0
    };

    // Assert
    Assert.Null(progress.ProgressPercentage);
  }

  [Theory]
  [InlineData(0, 100, 0.0)]
  [InlineData(50, 100, 50.0)]
  [InlineData(100, 100, 100.0)]
  [InlineData(75, 200, 37.5)]
  public void ExportProgress_ProgressPercentage_CalculatesVariousScenarios(
    int processed, 
    int total, 
    double expected)
  {
    // Arrange & Act
    var progress = new ExportProgress
    {
      ProcessedEvents = processed,
      TotalEstimatedEvents = total
    };

    // Assert
    Assert.Equal(expected, progress.ProgressPercentage);
  }

  [Fact]
  public void ExportProgress_Properties_CanBeSet()
  {
    // Arrange & Act
    var progress = new ExportProgress
    {
      ProcessedEvents = 100,
      TotalEstimatedEvents = 200,
      FilesWritten = 5,
      CurrentBatch = 10,
      LastSequence = 1000
    };

    // Assert
    Assert.Equal(100, progress.ProcessedEvents);
    Assert.Equal(200, progress.TotalEstimatedEvents);
    Assert.Equal(5, progress.FilesWritten);
    Assert.Equal(10, progress.CurrentBatch);
    Assert.Equal(1000, progress.LastSequence);
  }

  [Fact]
  public void BatchProcessingResult_DefaultValues_AreCorrect()
  {
    // Arrange & Act
    var result = new BatchProcessingResult();

    // Assert
    Assert.Equal(0, result.ProcessedCount);
    Assert.Empty(result.FilesWritten);
    Assert.Equal(TimeSpan.Zero, result.ProcessingDuration);
  }

  [Fact]
  public void BatchProcessingResult_Properties_CanBeSet()
  {
    // Arrange
    var files = new List<string> { "file1.parquet", "file2.parquet" };
    var duration = TimeSpan.FromSeconds(30);

    // Act
    var result = new BatchProcessingResult
    {
      ProcessedCount = 1000,
      FilesWritten = files,
      ProcessingDuration = duration
    };

    // Assert
    Assert.Equal(1000, result.ProcessedCount);
    Assert.Equal(files, result.FilesWritten);
    Assert.Equal(2, result.FilesWritten.Count);
    Assert.Equal(duration, result.ProcessingDuration);
  }

  [Fact]
  public void BatchProcessingResult_FilesWritten_CanAddFiles()
  {
    // Arrange
    var result = new BatchProcessingResult();

    // Act
    result.FilesWritten.Add("file1.parquet");
    result.FilesWritten.Add("file2.parquet");

    // Assert
    Assert.Equal(2, result.FilesWritten.Count);
    Assert.Contains("file1.parquet", result.FilesWritten);
    Assert.Contains("file2.parquet", result.FilesWritten);
  }
}