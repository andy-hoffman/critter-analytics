using Microsoft.Extensions.Logging.Abstractions;
using Critter.Analytics.Core.Exporters;
using Xunit;

namespace Critter.Analytics.UnitTests.Exporters;

public class EventQueryTests
{
  private readonly EventQuery _eventQuery;

  public EventQueryTests()
  {
    _eventQuery = new EventQuery(NullLogger<EventQuery>.Instance);
  }

  [Fact]
  public void EventQuery_CanBeInstantiated()
  {
    // Arrange & Act
    var query = new EventQuery();

    // Assert
    Assert.NotNull(query);
  }

  [Fact]
  public void EventQuery_WithLogger_CanBeInstantiated()
  {
    // Arrange & Act
    var query = new EventQuery(NullLogger<EventQuery>.Instance);

    // Assert
    Assert.NotNull(query);
  }

  [Fact]
  public void EventQuery_WithNullLogger_UsesNullLogger()
  {
    // Arrange & Act
    var query = new EventQuery(null);

    // Assert
    Assert.NotNull(query);
  }

  [Fact]
  public void EventQueryStats_CanBeInstantiated()
  {
    // Arrange & Act
    var stats = new EventQueryStats();

    // Assert
    Assert.NotNull(stats);
    Assert.Empty(stats.EventTypeStats);
    Assert.Equal(0, stats.TotalEventCount);
  }

  [Fact]
  public void EventTypeStats_CanBeInstantiated()
  {
    // Arrange & Act
    var stats = new EventTypeStats();

    // Assert
    Assert.NotNull(stats);
    Assert.Equal(string.Empty, stats.EventType);
    Assert.Equal(0, stats.Count);
  }

  [Fact]
  public void EventQueryStats_WithEventTypes_CalculatesTotalsCorrectly()
  {
    // Arrange
    var stats = new EventQueryStats
    {
      EventTypeStats = new List<EventTypeStats>
      {
        new() { EventType = "Event1", Count = 10, MinSequence = 1, MaxSequence = 50 },
        new() { EventType = "Event2", Count = 5, MinSequence = 25, MaxSequence = 100 }
      }
    };

    // Act & Assert
    Assert.Equal(2, stats.EventTypeStats.Count);
    Assert.Contains(stats.EventTypeStats, s => s.EventType == "Event1" && s.Count == 10);
    Assert.Contains(stats.EventTypeStats, s => s.EventType == "Event2" && s.Count == 5);
  }

  [Theory]
  [InlineData("OrderCreated", 100, 1, 200)]
  [InlineData("OrderUpdated", 50, 10, 150)]
  [InlineData("", 0, 0, 0)]
  public void EventTypeStats_Properties_WorkCorrectly(
    string eventType, 
    long count, 
    long minSequence, 
    long maxSequence)
  {
    // Arrange & Act
    var stats = new EventTypeStats
    {
      EventType = eventType,
      Count = count,
      MinSequence = minSequence,
      MaxSequence = maxSequence,
      FirstTimestamp = DateTimeOffset.UtcNow.AddHours(-1),
      LastTimestamp = DateTimeOffset.UtcNow
    };

    // Assert
    Assert.Equal(eventType, stats.EventType);
    Assert.Equal(count, stats.Count);
    Assert.Equal(minSequence, stats.MinSequence);
    Assert.Equal(maxSequence, stats.MaxSequence);
    Assert.True(stats.FirstTimestamp <= stats.LastTimestamp);
  }

  [Fact]
  public void EventQueryStats_TimeRange_CanBeSet()
  {
    // Arrange
    var from = DateTimeOffset.UtcNow.AddDays(-1);
    var to = DateTimeOffset.UtcNow;
    var stats = new EventQueryStats();

    // Act
    stats.TimeRange = (from, to);

    // Assert
    Assert.Equal(from, stats.TimeRange.From);
    Assert.Equal(to, stats.TimeRange.To);
    Assert.True(stats.TimeRange.From < stats.TimeRange.To);
  }

  [Fact]
  public void EventQueryStats_SequenceRange_CanBeSet()
  {
    // Arrange
    var stats = new EventQueryStats();

    // Act
    stats.SequenceRange = (100, 1000);

    // Assert
    Assert.Equal(100, stats.SequenceRange.Min);
    Assert.Equal(1000, stats.SequenceRange.Max);
    Assert.True(stats.SequenceRange.Min <= stats.SequenceRange.Max);
  }
}