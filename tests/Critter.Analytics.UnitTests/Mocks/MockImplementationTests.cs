using Critter.Analytics.Core.Models;
using Critter.Analytics.UnitTests.Mocks;

namespace Critter.Analytics.UnitTests.Mocks;

public class MockImplementationTests
{
  [Fact]
  public async Task MockExportStateTracker_SaveAndRetrieveCheckpoint_WorksCorrectly()
  {
    // Arrange
    var tracker = new MockExportStateTracker();
    var checkpoint = new ExportCheckpoint
    {
      ScheduleName = "test-schedule",
      Timestamp = DateTimeOffset.UtcNow,
      EventSequence = 100,
      RecordCounts = new Dictionary<string, long> { ["events"] = 50 }
    };

    // Act
    await tracker.SaveCheckpoint(checkpoint);
    var retrieved = await tracker.GetLastCheckpoint("test-schedule");

    // Assert
    Assert.NotNull(retrieved);
    Assert.Equal("test-schedule", retrieved!.ScheduleName);
    Assert.Equal(100, retrieved.EventSequence);
  }

  [Fact]
  public void MockEventBuffer_AddAndTakeEvents_WorksCorrectly()
  {
    // Arrange
    var buffer = new MockEventBuffer(capacity: 10);
    var @event = new BufferedEvent
    {
      StreamId = "stream-1",
      StreamType = "Order",
      Event = new { OrderId = 123 },
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var added = buffer.TryAdd(@event);
    var taken = buffer.TryTake(out var takenEvent);

    // Assert
    Assert.True(added);
    Assert.True(taken);
    Assert.NotNull(takenEvent);
    Assert.Equal("stream-1", takenEvent!.StreamId);
  }

  [Fact]
  public async Task MockEventBuffer_TakeBatchAsync_WorksCorrectly()
  {
    // Arrange
    var buffer = new MockEventBuffer();
    var events = Enumerable.Range(1, 5)
      .Select(i => new BufferedEvent
      {
        StreamId = $"stream-{i}",
        StreamType = "Order",
        Event = new { OrderId = i },
        Timestamp = DateTimeOffset.UtcNow
      });

    buffer.AddRange(events);

    // Act
    var batch = await buffer.TakeBatchAsync(3, TimeSpan.FromSeconds(1));

    // Assert
    Assert.Equal(3, batch.Count);
    Assert.Equal(2, buffer.Count);
  }

  [Fact]
  public async Task MockStorageProvider_WriteAndReadData_WorksCorrectly()
  {
    // Arrange
    var storage = new MockStorageProvider();
    var data = "test data"u8.ToArray();
    var path = "test/file.txt";

    // Act
    using var writeStream = new MemoryStream(data);
    var writtenPath = await storage.WriteAsync(writeStream, path);
    
    var exists = await storage.ExistsAsync(path);
    
    using var readStream = await storage.ReadAsync(path);
    using var reader = new StreamReader(readStream);
    var readData = await reader.ReadToEndAsync();

    // Assert
    Assert.Equal(path, writtenPath);
    Assert.True(exists);
    Assert.Equal("test data", readData);
  }

  [Fact]
  public async Task MockEventStreamExporter_TracksExportCalls_Correctly()
  {
    // Arrange
    var exporter = new MockEventStreamExporter();
    var from = DateTimeOffset.UtcNow.AddDays(-1);
    var to = DateTimeOffset.UtcNow;

    // Act
    await exporter.ExportFull(from, to);
    await exporter.ExportIncremental(from, to, 100);

    // Assert
    var calls = exporter.GetExportCalls();
    Assert.Equal(2, calls.Count);
    Assert.Equal((from, to, null), calls[0]);
    Assert.Equal((from, to, 100L), calls[1]);
  }

  [Fact]
  public async Task MockAggregateExporter_ExportSnapshots_WorksCorrectly()
  {
    // Arrange
    var exporter = new MockAggregateExporter();
    var customResult = ComponentExportResult.CreateSuccess("CustomAggregates", 999, TimeSpan.FromMinutes(10));
    exporter.SetTypeSpecificResult<string>(customResult);

    // Act
    var result = await exporter.ExportSnapshots<string>();

    // Assert
    Assert.Same(customResult, result);
    Assert.Equal(999, result.RecordCount);
    Assert.Equal(TimeSpan.FromMinutes(10), result.Duration);
  }

  [Fact]
  public async Task MockTimeSeriesExporter_ExportLatestMetrics_ReturnsConfiguredResult()
  {
    // Arrange
    var exporter = new MockTimeSeriesExporter();
    var expectedResult = ComponentExportResult.CreateSuccess("CustomMetrics", 42, TimeSpan.FromSeconds(7));
    exporter.SetNextResult(expectedResult);

    // Act
    var results = await exporter.ExportLatestMetrics();

    // Assert
    Assert.Single(results);
    Assert.Same(expectedResult, results[0]);
  }

  private class TestAggregate
  {
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
  }

  private class TestMetrics
  {
    public DateTimeOffset Timestamp { get; set; }
    public double Value { get; set; }
  }
}