using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Models;

public class ExportResultTests
{
  [Fact]
  public void CreateSuccess_WithAllSuccessfulResults_SetsSuccessTrue()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateSuccess("Aggregates", 50, TimeSpan.FromMinutes(2)),
      ComponentExportResult.CreateSuccess("TimeSeries", 25, TimeSpan.FromMinutes(3))
    }.AsReadOnly();

    // Act
    var exportResult = ExportResult.CreateSuccess(results);

    // Assert
    Assert.True(exportResult.Success);
    Assert.Equal(results, exportResult.Results);
  }

  [Fact]
  public void CreateSuccess_WithAnyFailedResult_SetsSuccessFalse()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateFailure("Aggregates", TimeSpan.FromMinutes(2), "Database error"),
      ComponentExportResult.CreateSuccess("TimeSeries", 25, TimeSpan.FromMinutes(3))
    }.AsReadOnly();

    // Act
    var exportResult = ExportResult.CreateSuccess(results);

    // Assert
    Assert.False(exportResult.Success);
    Assert.Equal(results, exportResult.Results);
  }

  [Fact]
  public void CreateFailure_SetsSuccessFalse()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateFailure("EventStreams", TimeSpan.FromMinutes(1), "Error 1"),
      ComponentExportResult.CreateFailure("Aggregates", TimeSpan.FromMinutes(2), "Error 2")
    }.AsReadOnly();

    // Act
    var exportResult = ExportResult.CreateFailure(results);

    // Assert
    Assert.False(exportResult.Success);
    Assert.Equal(results, exportResult.Results);
  }

  [Fact]
  public void TotalRecordCount_SumsAllComponentRecordCounts()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateSuccess("Aggregates", 50, TimeSpan.FromMinutes(2)),
      ComponentExportResult.CreateSuccess("TimeSeries", 25, TimeSpan.FromMinutes(3))
    }.AsReadOnly();

    var exportResult = new ExportResult { Success = true, Results = results };

    // Act
    var totalRecordCount = exportResult.TotalRecordCount;

    // Assert
    Assert.Equal(175, totalRecordCount);
  }

  [Fact]
  public void TotalDuration_ReturnsMaximumDuration()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateSuccess("Aggregates", 50, TimeSpan.FromMinutes(5)), // Max
      ComponentExportResult.CreateSuccess("TimeSeries", 25, TimeSpan.FromMinutes(3))
    }.AsReadOnly();

    var exportResult = new ExportResult { Success = true, Results = results };

    // Act
    var totalDuration = exportResult.TotalDuration;

    // Assert
    Assert.Equal(TimeSpan.FromMinutes(5), totalDuration);
  }

  [Fact]
  public void TotalDuration_WithNoResults_ReturnsZero()
  {
    // Arrange
    var exportResult = new ExportResult 
    { 
      Success = true, 
      Results = new List<ComponentExportResult>().AsReadOnly() 
    };

    // Act
    var totalDuration = exportResult.TotalDuration;

    // Assert
    Assert.Equal(TimeSpan.Zero, totalDuration);
  }

  [Fact]
  public void FailedComponentCount_CountsFailedComponents()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateFailure("Aggregates", TimeSpan.FromMinutes(2), "Error 1"),
      ComponentExportResult.CreateFailure("TimeSeries", TimeSpan.FromMinutes(3), "Error 2")
    }.AsReadOnly();

    var exportResult = new ExportResult { Success = false, Results = results };

    // Act
    var failedCount = exportResult.FailedComponentCount;

    // Assert
    Assert.Equal(2, failedCount);
  }

  [Fact]
  public void ErrorMessages_ReturnsOnlyNonEmptyErrorMessages()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateFailure("Aggregates", TimeSpan.FromMinutes(2), "Database connection failed"),
      new ComponentExportResult 
      { 
        Type = "TimeSeries", 
        Success = false, 
        RecordCount = 0, 
        Duration = TimeSpan.FromMinutes(1),
        ErrorMessage = "" 
      },
      new ComponentExportResult 
      { 
        Type = "Other", 
        Success = false, 
        RecordCount = 0, 
        Duration = TimeSpan.FromMinutes(1) 
      }
    }.AsReadOnly();

    var exportResult = new ExportResult { Success = false, Results = results };

    // Act
    var errorMessages = exportResult.ErrorMessages.ToList();

    // Assert
    Assert.Single(errorMessages);
    Assert.Equal("Database connection failed", errorMessages[0]);
  }

  [Fact]
  public void Aggregate_WithParams_AggregatesCorrectly()
  {
    // Arrange
    var result1 = ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1));
    var result2 = ComponentExportResult.CreateSuccess("Aggregates", 50, TimeSpan.FromMinutes(2));

    // Act
    var exportResult = ExportResult.Aggregate(result1, result2);

    // Assert
    Assert.True(exportResult.Success);
    Assert.Contains(result1, exportResult.Results);
    Assert.Contains(result2, exportResult.Results);
    Assert.Equal(150, exportResult.TotalRecordCount);
  }

  [Fact]
  public void Aggregate_WithEnumerable_AggregatesCorrectly()
  {
    // Arrange
    var results = new[]
    {
      ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)),
      ComponentExportResult.CreateFailure("Aggregates", TimeSpan.FromMinutes(2), "Error")
    };

    // Act
    var exportResult = ExportResult.Aggregate(results);

    // Assert
    Assert.False(exportResult.Success); // One failed
    Assert.Equal(2, exportResult.Results.Count);
    Assert.Equal(1, exportResult.FailedComponentCount);
  }

  [Fact]
  public void TotalDataSizeBytes_SumsAllComponentSizes()
  {
    // Arrange
    var results = new List<ComponentExportResult>
    {
      new() 
      { 
        Type = "Events", 
        Success = true, 
        RecordCount = 100, 
        Duration = TimeSpan.FromMinutes(1),
        DataSizeBytes = 1024 
      },
      new() 
      { 
        Type = "Aggregates", 
        Success = true, 
        RecordCount = 50, 
        Duration = TimeSpan.FromMinutes(2),
        DataSizeBytes = 2048 
      }
    }.AsReadOnly();

    var exportResult = new ExportResult { Success = true, Results = results };

    // Act
    var totalSize = exportResult.TotalDataSizeBytes;

    // Assert
    Assert.Equal(3072, totalSize);
  }

  [Fact]
  public void CompletedAt_IsSetToCurrentTime()
  {
    // Arrange
    var before = DateTimeOffset.UtcNow;
    
    // Act
    var exportResult = new ExportResult 
    { 
      Success = true, 
      Results = new List<ComponentExportResult>().AsReadOnly() 
    };
    
    var after = DateTimeOffset.UtcNow;

    // Assert
    Assert.True(exportResult.CompletedAt >= before);
    Assert.True(exportResult.CompletedAt <= after);
  }
}