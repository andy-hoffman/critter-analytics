using System.Text.Json;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Models;

public class ExportCheckpointTests
{
  [Fact]
  public void Constructor_SetsRequiredProperties()
  {
    // Arrange
    var scheduleName = "test-schedule";
    var timestamp = DateTimeOffset.UtcNow;
    var eventSequence = 12345L;
    var recordCounts = new Dictionary<string, long> { ["events"] = 100, ["aggregates"] = 50 };

    // Act
    var checkpoint = new ExportCheckpoint
    {
      ScheduleName = scheduleName,
      Timestamp = timestamp,
      EventSequence = eventSequence,
      RecordCounts = recordCounts
    };

    // Assert
    Assert.Equal(scheduleName, checkpoint.ScheduleName);
    Assert.Equal(timestamp, checkpoint.Timestamp);
    Assert.Equal(eventSequence, checkpoint.EventSequence);
    Assert.Equal(recordCounts["events"], checkpoint.RecordCounts["events"]);
    Assert.Equal(recordCounts["aggregates"], checkpoint.RecordCounts["aggregates"]);
    Assert.NotEqual(Guid.Empty, checkpoint.Id);
    Assert.True(Math.Abs((checkpoint.CreatedAt - DateTimeOffset.UtcNow).TotalSeconds) < 1);
  }

  [Fact]
  public void Equals_ReturnsTrueForSameValues()
  {
    // Arrange
    var timestamp = DateTimeOffset.UtcNow;
    var recordCounts = new Dictionary<string, long> { ["events"] = 100 };
    
    var checkpoint1 = new ExportCheckpoint
    {
      ScheduleName = "test",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = recordCounts
    };

    var checkpoint2 = new ExportCheckpoint
    {
      ScheduleName = "test",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = recordCounts
    };

    // Act & Assert
    Assert.Equal(checkpoint1, checkpoint2);
    Assert.True(checkpoint1 == checkpoint2);
    Assert.False(checkpoint1 != checkpoint2);
  }

  [Fact]
  public void Equals_ReturnsFalseForDifferentValues()
  {
    // Arrange
    var timestamp = DateTimeOffset.UtcNow;
    var recordCounts = new Dictionary<string, long> { ["events"] = 100 };
    
    var checkpoint1 = new ExportCheckpoint
    {
      ScheduleName = "test1",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = recordCounts
    };

    var checkpoint2 = new ExportCheckpoint
    {
      ScheduleName = "test2",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = recordCounts
    };

    // Act & Assert
    Assert.NotEqual(checkpoint1, checkpoint2);
    Assert.False(checkpoint1 == checkpoint2);
    Assert.True(checkpoint1 != checkpoint2);
  }

  [Fact]
  public void Equals_HandlesDifferentRecordCounts()
  {
    // Arrange
    var timestamp = DateTimeOffset.UtcNow;
    
    var checkpoint1 = new ExportCheckpoint
    {
      ScheduleName = "test",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = new Dictionary<string, long> { ["events"] = 100 }
    };

    var checkpoint2 = new ExportCheckpoint
    {
      ScheduleName = "test",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = new Dictionary<string, long> { ["events"] = 200 }
    };

    // Act & Assert
    Assert.NotEqual(checkpoint1, checkpoint2);
  }

  [Fact]
  public void GetHashCode_IsSameForEqualObjects()
  {
    // Arrange
    var timestamp = DateTimeOffset.UtcNow;
    var recordCounts = new Dictionary<string, long> { ["events"] = 100 };
    
    var checkpoint1 = new ExportCheckpoint
    {
      ScheduleName = "test",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = recordCounts
    };

    var checkpoint2 = new ExportCheckpoint
    {
      ScheduleName = "test",
      Timestamp = timestamp,
      EventSequence = 123,
      RecordCounts = recordCounts
    };

    // Act & Assert
    Assert.Equal(checkpoint1.GetHashCode(), checkpoint2.GetHashCode());
  }

  [Fact]
  public void JsonSerialization_RoundTripWorks()
  {
    // Arrange
    var original = new ExportCheckpoint
    {
      ScheduleName = "test-schedule",
      Timestamp = DateTimeOffset.UtcNow,
      EventSequence = 12345L,
      RecordCounts = new Dictionary<string, long> { ["events"] = 100, ["aggregates"] = 50 }
    };

    // Act
    var json = JsonSerializer.Serialize(original);
    var deserialized = JsonSerializer.Deserialize<ExportCheckpoint>(json);

    // Assert
    Assert.NotNull(deserialized);
    Assert.Equal(original.ScheduleName, deserialized!.ScheduleName);
    Assert.True(Math.Abs((deserialized.Timestamp - original.Timestamp).TotalMilliseconds) < 1);
    Assert.Equal(original.EventSequence, deserialized.EventSequence);
    Assert.Equal(original.RecordCounts["events"], deserialized.RecordCounts["events"]);
    Assert.Equal(original.RecordCounts["aggregates"], deserialized.RecordCounts["aggregates"]);
  }
}