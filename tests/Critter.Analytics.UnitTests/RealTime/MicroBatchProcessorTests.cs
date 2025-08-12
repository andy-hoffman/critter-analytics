using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.RealTime;
using Critter.Analytics.Core.Writers;
using Xunit;

namespace Critter.Analytics.UnitTests.RealTime;

public class MicroBatchProcessorTests
{
  private readonly IPartitionStrategy _partitionStrategy;
  private readonly ILogger<MicroBatchProcessor> _logger;
  private readonly MicroBatchProcessor _processor;

  public MicroBatchProcessorTests()
  {
    _partitionStrategy = Substitute.For<IPartitionStrategy>();
    _logger = Substitute.For<ILogger<MicroBatchProcessor>>();
    _processor = new MicroBatchProcessor(_partitionStrategy, _logger, maxBatchSize: 100, maxBatchBytes: 10000);
  }

  [Fact]
  public async Task ProcessBatch_EmptyList_ReturnsEmptyResult()
  {
    // Arrange
    var events = new List<BufferedEvent>();
    
    // Act
    var result = await _processor.ProcessBatch(events);
    
    // Assert
    Assert.Empty(result);
  }

  [Fact]
  public async Task ProcessBatch_GroupsByPartition()
  {
    // Arrange
    var events = new List<BufferedEvent>
    {
      CreateBufferedEvent("Event1", DateTime.UtcNow),
      CreateBufferedEvent("Event2", DateTime.UtcNow.AddHours(1)),
      CreateBufferedEvent("Event3", DateTime.UtcNow),
      CreateBufferedEvent("Event4", DateTime.UtcNow.AddHours(1))
    };
    
    _partitionStrategy.GetPartitionPath(
      Arg.Is<DateTimeOffset>(d => d.Hour == DateTime.UtcNow.Hour),
      Arg.Any<string>(), Arg.Any<string>())
      .Returns("partition1");
    
    _partitionStrategy.GetPartitionPath(
      Arg.Is<DateTimeOffset>(d => d.Hour == DateTime.UtcNow.AddHours(1).Hour),
      Arg.Any<string>(), Arg.Any<string>())
      .Returns("partition2");
    
    // Act
    var result = await _processor.ProcessBatch(events);
    
    // Assert
    Assert.Equal(2, result.Count);
    Assert.Contains(result, b => b.PartitionPath == "partition1" && b.Events.Count == 2);
    Assert.Contains(result, b => b.PartitionPath == "partition2" && b.Events.Count == 2);
  }

  [Fact]
  public async Task ProcessBatch_SplitsLargeBatches()
  {
    // Arrange - use smaller batch size for test
    var processor = new MicroBatchProcessor(_partitionStrategy, _logger, maxBatchSize: 100);
    var events = new List<BufferedEvent>();
    for (int i = 0; i < 250; i++) // More than maxBatchSize (100)
    {
      events.Add(CreateBufferedEvent($"Event{i}", DateTime.UtcNow));
    }
    
    _partitionStrategy.GetPartitionPath(Arg.Any<DateTimeOffset>(), Arg.Any<string>(), Arg.Any<string>())
      .Returns("partition1");
    
    // Act
    var result = await processor.ProcessBatch(events);
    
    // Assert
    Assert.Equal(3, result.Count); // Should be split into 3 batches (100, 100, 50)
    Assert.Equal(100, result[0].Events.Count);
    Assert.Equal(100, result[1].Events.Count);
    Assert.Equal(50, result[2].Events.Count);
  }

  [Fact]
  public async Task ProcessBatch_SplitsBySize()
  {
    // Arrange
    var processor = new MicroBatchProcessor(_partitionStrategy, _logger, maxBatchSize: 100, maxBatchBytes: 1000);
    var events = new List<BufferedEvent>();
    
    // Create events that will exceed byte limit before count limit
    for (int i = 0; i < 10; i++)
    {
      events.Add(CreateLargeBufferedEvent($"Event{i}", DateTime.UtcNow));
    }
    
    _partitionStrategy.GetPartitionPath(Arg.Any<DateTimeOffset>(), Arg.Any<string>(), Arg.Any<string>())
      .Returns("partition1");
    
    // Act
    var result = await processor.ProcessBatch(events);
    
    // Assert
    Assert.True(result.Count > 1); // Should be split due to size limit
    Assert.All(result, batch => Assert.True(batch.EstimatedSize <= 1000 || batch.Events.Count == 1));
  }

  [Fact]
  public void ValidateBatch_ValidBatch_ReturnsTrue()
  {
    // Arrange
    var batch = new MicroBatch
    {
      Events = new List<BufferedEvent> { CreateBufferedEvent("Test", DateTime.UtcNow) },
      PartitionPath = "valid/path",
      EstimatedSize = 100
    };
    
    // Act
    var result = _processor.ValidateBatch(batch);
    
    // Assert
    Assert.True(result);
  }

  [Fact]
  public void ValidateBatch_EmptyBatch_ReturnsFalse()
  {
    // Arrange
    var batch = new MicroBatch
    {
      Events = new List<BufferedEvent>(),
      PartitionPath = "valid/path",
      EstimatedSize = 0
    };
    
    // Act
    var result = _processor.ValidateBatch(batch);
    
    // Assert
    Assert.False(result);
  }

  [Fact]
  public void ValidateBatch_MissingPartitionPath_ReturnsFalse()
  {
    // Arrange
    var batch = new MicroBatch
    {
      Events = new List<BufferedEvent> { CreateBufferedEvent("Test", DateTime.UtcNow) },
      PartitionPath = "",
      EstimatedSize = 100
    };
    
    // Act
    var result = _processor.ValidateBatch(batch);
    
    // Assert
    Assert.False(result);
  }

  [Fact]
  public void ValidateBatch_ExceedsMaxSize_ReturnsFalse()
  {
    // Arrange
    var events = new List<BufferedEvent>();
    for (int i = 0; i < 150; i++) // More than maxBatchSize
    {
      events.Add(CreateBufferedEvent($"Event{i}", DateTime.UtcNow));
    }
    
    var batch = new MicroBatch
    {
      Events = events,
      PartitionPath = "valid/path",
      EstimatedSize = 1000
    };
    
    // Act
    var result = _processor.ValidateBatch(batch);
    
    // Assert
    Assert.False(result);
  }

  [Fact]
  public async Task OptimizeBatches_MergesSmallBatches()
  {
    // Arrange
    var batches = new List<MicroBatch>
    {
      new MicroBatch
      {
        Events = CreateEvents(10),
        PartitionPath = "path1",
        EstimatedSize = 100
      },
      new MicroBatch
      {
        Events = CreateEvents(15),
        PartitionPath = "path1",
        EstimatedSize = 150
      },
      new MicroBatch
      {
        Events = CreateEvents(20),
        PartitionPath = "path1",
        EstimatedSize = 200
      }
    };
    
    // Act
    var result = await _processor.OptimizeBatches(batches);
    
    // Assert
    Assert.Single(result); // Should merge into one batch
    Assert.Equal(45, result[0].Events.Count);
    Assert.Equal("path1", result[0].PartitionPath);
  }

  [Fact]
  public async Task OptimizeBatches_MaintainsPartitionSeparation()
  {
    // Arrange
    var batches = new List<MicroBatch>
    {
      new MicroBatch
      {
        Events = CreateEvents(10),
        PartitionPath = "path1",
        EstimatedSize = 100
      },
      new MicroBatch
      {
        Events = CreateEvents(15),
        PartitionPath = "path2",
        EstimatedSize = 150
      },
      new MicroBatch
      {
        Events = CreateEvents(20),
        PartitionPath = "path1",
        EstimatedSize = 200
      }
    };
    
    // Act
    var result = await _processor.OptimizeBatches(batches);
    
    // Assert
    Assert.Equal(2, result.Count); // Should maintain partition separation
    Assert.Contains(result, b => b.PartitionPath == "path1" && b.Events.Count == 30);
    Assert.Contains(result, b => b.PartitionPath == "path2" && b.Events.Count == 15);
  }

  [Fact]
  public void GetStatistics_CalculatesCorrectly()
  {
    // Arrange
    var batches = new List<MicroBatch>
    {
      new MicroBatch
      {
        Events = CreateEvents(10),
        PartitionPath = "path1",
        EstimatedSize = 1000
      },
      new MicroBatch
      {
        Events = CreateEvents(20),
        PartitionPath = "path2",
        EstimatedSize = 2000
      },
      new MicroBatch
      {
        Events = CreateEvents(30),
        PartitionPath = "path1",
        EstimatedSize = 3000
      }
    };
    
    // Act
    var stats = _processor.GetStatistics(batches);
    
    // Assert
    Assert.Equal(3, stats.TotalBatches);
    Assert.Equal(60, stats.TotalEvents);
    Assert.Equal(6000, stats.TotalBytes);
    Assert.Equal(20, stats.AverageEventsPerBatch);
    Assert.Equal(2000, stats.AverageBytesPerBatch);
    Assert.Equal(10, stats.MinEventsInBatch);
    Assert.Equal(30, stats.MaxEventsInBatch);
    Assert.Equal(2, stats.UniquePartitions);
  }

  private BufferedEvent CreateBufferedEvent(string data, DateTime timestamp)
  {
    return new BufferedEvent
    {
      Event = new TestEvent { Data = data },
      StreamId = Guid.NewGuid().ToString(),
      StreamType = "TestStream",
      Timestamp = timestamp
    };
  }

  private BufferedEvent CreateLargeBufferedEvent(string data, DateTime timestamp)
  {
    return new BufferedEvent
    {
      Event = new TestEvent { Data = new string('x', 500) }, // Large data
      StreamId = Guid.NewGuid().ToString(),
      StreamType = "TestStream",
      Timestamp = timestamp
    };
  }

  private List<BufferedEvent> CreateEvents(int count)
  {
    var events = new List<BufferedEvent>();
    for (int i = 0; i < count; i++)
    {
      events.Add(CreateBufferedEvent($"Event{i}", DateTime.UtcNow));
    }
    return events;
  }

  private class TestEvent
  {
    public string Data { get; set; } = string.Empty;
  }
}