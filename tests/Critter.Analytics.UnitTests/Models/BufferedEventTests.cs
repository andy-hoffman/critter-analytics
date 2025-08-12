using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Models;

public class BufferedEventTests
{
  private class SampleEvent
  {
    public string Message { get; set; } = "";
  }

  [Fact]
  public void Constructor_SetsRequiredProperties()
  {
    // Arrange
    var streamId = "stream-123";
    var streamType = "Order";
    var @event = new SampleEvent { Message = "Test" };
    var timestamp = DateTimeOffset.UtcNow;
    var version = 5L;
    var correlationId = "corr-123";
    var causationId = "cause-456";
    var estimatedSize = 1024;

    // Act
    var bufferedEvent = new BufferedEvent
    {
      StreamId = streamId,
      StreamType = streamType,
      Event = @event,
      Timestamp = timestamp,
      Version = version,
      CorrelationId = correlationId,
      CausationId = causationId,
      EstimatedSizeBytes = estimatedSize
    };

    // Assert
    Assert.Equal(streamId, bufferedEvent.StreamId);
    Assert.Equal(streamType, bufferedEvent.StreamType);
    Assert.Same(@event, bufferedEvent.Event);
    Assert.Equal(timestamp, bufferedEvent.Timestamp);
    Assert.Equal(version, bufferedEvent.Version);
    Assert.Equal(correlationId, bufferedEvent.CorrelationId);
    Assert.Equal(causationId, bufferedEvent.CausationId);
    Assert.Equal(estimatedSize, bufferedEvent.EstimatedSizeBytes);
  }

  [Fact]
  public void EventType_ReturnsCorrectTypeName()
  {
    // Arrange
    var bufferedEvent = new BufferedEvent
    {
      StreamId = "stream-123",
      StreamType = "Order",
      Event = new SampleEvent(),
      Timestamp = DateTimeOffset.UtcNow,
      EventType = nameof(SampleEvent)
    };

    // Act
    var eventType = bufferedEvent.EventType;

    // Assert
    Assert.Equal(nameof(SampleEvent), eventType);
  }

  [Fact]
  public void OptionalProperties_CanBeNull()
  {
    // Arrange & Act
    var bufferedEvent = new BufferedEvent
    {
      StreamId = "stream-123",
      StreamType = "Order",
      Event = new SampleEvent(),
      Timestamp = DateTimeOffset.UtcNow
    };

    // Assert
    Assert.Null(bufferedEvent.Version);
    Assert.Null(bufferedEvent.CorrelationId);
    Assert.Null(bufferedEvent.CausationId);
  }

  [Fact]
  public void WithComplexEventObject_HandlesCorrectly()
  {
    // Arrange
    var complexEvent = new
    {
      OrderId = Guid.NewGuid(),
      Amount = 99.99m,
      Items = new[] { "Item1", "Item2" },
      Metadata = new Dictionary<string, object> { ["key"] = "value" }
    };

    // Act
    var bufferedEvent = new BufferedEvent
    {
      StreamId = "order-stream",
      StreamType = "OrderAggregate",
      Event = complexEvent,
      Timestamp = DateTimeOffset.UtcNow,
      EstimatedSizeBytes = 512,
      EventType = complexEvent.GetType().Name
    };

    // Assert
    Assert.Same(complexEvent, bufferedEvent.Event);
    Assert.Contains("AnonymousType", bufferedEvent.EventType);
    Assert.Equal(512, bufferedEvent.EstimatedSizeBytes);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(1024)]
  [InlineData(int.MaxValue)]
  public void EstimatedSizeBytes_AcceptsValidValues(int size)
  {
    // Arrange & Act
    var bufferedEvent = new BufferedEvent
    {
      StreamId = "stream-123",
      StreamType = "Order",
      Event = new SampleEvent(),
      Timestamp = DateTimeOffset.UtcNow,
      EstimatedSizeBytes = size
    };

    // Assert
    Assert.Equal(size, bufferedEvent.EstimatedSizeBytes);
  }
}