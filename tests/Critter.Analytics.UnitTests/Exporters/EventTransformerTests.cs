using System.Text.Json;
using JasperFx.Events;
using Microsoft.Extensions.Logging.Abstractions;
using Critter.Analytics.Core.Exporters;
using Xunit;

namespace Critter.Analytics.UnitTests.Exporters;

public class EventTransformerTests
{
  private readonly EventTransformer _transformer;

  public EventTransformerTests()
  {
    _transformer = new EventTransformer(NullLogger<EventTransformer>.Instance);
  }

  [Fact]
  public async Task TransformSingleEventAsync_WithValidEvent_ReturnsExportedEvent()
  {
    // Arrange
    var mockEvent = CreateMockEvent();

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Equal(mockEvent.Id, result.EventId);
    Assert.Equal(mockEvent.EventTypeName, result.EventType);
    Assert.Equal((int)mockEvent.Version, result.EventVersion);
    Assert.Equal(mockEvent.Sequence, result.Sequence);
    Assert.Equal(mockEvent.StreamId.ToString(), result.StreamId);
    Assert.Equal(mockEvent.Timestamp, result.Timestamp);
  }

  [Fact]
  public async Task TransformSingleEventAsync_WithEventData_SerializesDataCorrectly()
  {
    // Arrange
    var eventData = new TestEventData { Name = "Test", Value = 42 };
    var mockEvent = CreateMockEvent(eventData);

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Contains("Test", result.EventData);
    Assert.Contains("42", result.EventData);
    Assert.Equal(eventData.GetType().FullName, result.EventDataType);
  }

  [Fact]
  public async Task TransformSingleEventAsync_WithHeaders_SerializesHeadersCorrectly()
  {
    // Arrange
    var headers = new Dictionary<string, object>
    {
      { "CorrelationId", "test-correlation-id" },
      { "UserId", "test-user-id" }
    };
    var mockEvent = CreateMockEvent(headers: headers);

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Equal("test-correlation-id", result.CorrelationId);
    Assert.Equal("test-user-id", result.UserId);
    Assert.Contains("test-correlation-id", result.Headers);
  }

  [Fact]
  public async Task TransformSingleEventAsync_SetsPartitioningFields()
  {
    // Arrange
    var timestamp = new DateTimeOffset(2023, 6, 15, 14, 30, 0, TimeSpan.Zero);
    var mockEvent = CreateMockEvent(timestamp: timestamp);

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Equal(2023, result.Year);
    Assert.Equal(6, result.Month);
    Assert.Equal(15, result.Day);
    Assert.Equal(14, result.Hour);
    Assert.Equal(DateOnly.FromDateTime(timestamp.Date), result.Date);
  }

  [Fact]
  public async Task TransformEventsAsync_WithMultipleEvents_TransformsAll()
  {
    // Arrange
    var events = new List<IEvent>
    {
      CreateMockEvent(eventType: "Event1"),
      CreateMockEvent(eventType: "Event2"),
      CreateMockEvent(eventType: "Event3")
    };

    // Act
    var results = await _transformer.TransformEventsAsync(events);

    // Assert
    Assert.Equal(3, results.Count);
    Assert.Equal("Event1", results[0].EventType);
    Assert.Equal("Event2", results[1].EventType);
    Assert.Equal("Event3", results[2].EventType);
  }

  [Fact]
  public async Task TransformEventsAsync_WithFailingEvent_CreatesNormalRecord()
  {
    // Arrange
    var mockEvent = CreateMockFailingEvent();
    var events = new List<IEvent> { mockEvent };

    // Act
    var results = await _transformer.TransformEventsAsync(events);

    // Assert
    Assert.Single(results);
    // The event should be processed normally - circular references are handled by the serializer
    Assert.Equal("FailingEvent", results[0].EventType);
    Assert.NotEmpty(results[0].EventData);
  }

  [Fact]
  public async Task TransformAndPartitionEventsAsync_GroupsByPartition()
  {
    // Arrange
    var timestamp1 = new DateTimeOffset(2023, 6, 15, 14, 0, 0, TimeSpan.Zero);
    var timestamp2 = new DateTimeOffset(2023, 6, 15, 15, 0, 0, TimeSpan.Zero);
    var events = new List<IEvent>
    {
      CreateMockEvent(eventType: "TestEvent", timestamp: timestamp1),
      CreateMockEvent(eventType: "TestEvent", timestamp: timestamp2),
      CreateMockEvent(eventType: "OtherEvent", timestamp: timestamp1)
    };

    // Act
    var partitioned = await _transformer.TransformAndPartitionEventsAsync(events);

    // Assert
    Assert.Equal(3, partitioned.Count); // Different hour and event type = 3 partitions
    Assert.All(partitioned.Values, partition => Assert.NotEmpty(partition));
  }

  [Fact]
  public void PartitionKey_ToString_ReturnsExpectedFormat()
  {
    // Arrange
    var partitionKey = new PartitionKey("OrderCreated", 2023, 6, 15, 14);

    // Act
    var result = partitionKey.ToString();

    // Assert
    Assert.Equal("OrderCreated/2023/06/15/14", result);
  }

  [Theory]
  [InlineData("Order", "Order:123")]
  [InlineData("Customer", "Customer:456")]
  [InlineData("Events", "TestEvent", "Customer.Events.Created")]
  [InlineData("Unknown", "TestEvent", "SimpleEvent")]
  public async Task TransformSingleEventAsync_DeterminesStreamTypeCorrectly(
    string expectedStreamType, 
    string streamKey, 
    string? eventTypeName = null)
  {
    // Arrange
    var mockEvent = CreateMockEvent(
      streamKey: streamKey,
      eventType: eventTypeName ?? "TestEvent");

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Equal(expectedStreamType, result.StreamType);
  }

  [Fact]
  public async Task TransformEventsAsync_WithCancellation_CompletesGracefully()
  {
    // Arrange
    var events = Enumerable.Range(1, 10).Select(_ => CreateMockEvent()).ToList();
    using var cts = new CancellationTokenSource();
    cts.Cancel(); // Pre-cancel the token

    // Act
    var results = await _transformer.TransformEventsAsync(events, cts.Token);

    // Assert - Should complete gracefully even with cancelled token
    Assert.NotNull(results);
  }

  [Fact]
  public async Task TransformSingleEventAsync_WithNullEventData_HandlesSafely()
  {
    // Arrange
    var mockEvent = new MockEvent
    {
      Id = Guid.NewGuid(),
      EventTypeName = "TestEvent",
      Version = 1,
      Sequence = 1,
      StreamId = Guid.NewGuid(),
      Timestamp = DateTimeOffset.UtcNow,
      Data = null, // Explicitly set to null
      Headers = new Dictionary<string, object>(),
      StreamKey = "Test:123"
    };

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Equal("{}", result.EventData);
    Assert.Equal("", result.EventDataType);
  }

  [Fact]
  public async Task TransformSingleEventAsync_WithEmptyHeaders_HandlesSafely()
  {
    // Arrange
    var mockEvent = CreateMockEvent(headers: new Dictionary<string, object>());

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);

    // Assert
    Assert.Equal("{}", result.Headers);
    Assert.Null(result.CorrelationId);
    Assert.Null(result.UserId);
  }

  [Fact]
  public async Task TransformSingleEventAsync_SetsProcessingMetadata()
  {
    // Arrange
    var beforeTransform = DateTimeOffset.UtcNow;
    var mockEvent = CreateMockEvent();

    // Act
    var result = await _transformer.TransformSingleEventAsync(mockEvent);
    var afterTransform = DateTimeOffset.UtcNow;

    // Assert
    Assert.True(result.ExportedAt >= beforeTransform);
    Assert.True(result.ExportedAt <= afterTransform);
    Assert.Equal("1.0", result.ProcessingVersion);
  }

  private static MockEvent CreateMockEvent(
    object? eventData = null,
    Dictionary<string, object>? headers = null,
    string eventType = "TestEvent",
    DateTimeOffset? timestamp = null,
    string? streamKey = null)
  {
    return new MockEvent
    {
      Id = Guid.NewGuid(),
      EventTypeName = eventType,
      Version = 1,
      Sequence = Random.Shared.NextInt64(1, 1000000),
      StreamId = Guid.NewGuid(),
      Timestamp = timestamp ?? DateTimeOffset.UtcNow,
      Data = eventData ?? new TestEventData { Name = "Test", Value = 1 },
      Headers = headers ?? new Dictionary<string, object>(),
      StreamKey = streamKey ?? $"{eventType}:123"
    };
  }

  private static MockEvent CreateMockFailingEvent()
  {
    return new MockEvent
    {
      Id = Guid.NewGuid(),
      EventTypeName = "FailingEvent",
      Version = 1,
      Sequence = 1,
      StreamId = Guid.NewGuid(),
      Timestamp = DateTimeOffset.UtcNow,
      Data = new CircularReferenceData(), // This will cause serialization to fail
      Headers = new Dictionary<string, object>()
    };
  }

  private class TestEventData
  {
    public string Name { get; set; } = string.Empty;
    public int Value { get; set; }
  }

  private class CircularReferenceData
  {
    public CircularReferenceData()
    {
      Self = this; // Creates circular reference that will fail JSON serialization
    }
    public CircularReferenceData Self { get; set; } = null!;
  }

  private class MockEvent : IEvent
  {
    public Guid Id { get; set; }
    public long Sequence { get; set; }
    public long Version { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public Guid StreamId { get; set; }
    public string? StreamKey { get; set; } = string.Empty;
    public object Data { get; set; } = new object();
    public Type EventType { get; set; } = typeof(object);
    public string EventTypeName { get; set; } = string.Empty;
    public string DotNetTypeName { get; set; } = string.Empty;
    public Dictionary<string, object>? Headers { get; set; } = new();
    public bool IsArchived { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string? CorrelationId { get; set; }
    public string? CausationId { get; set; }
    public string? AggregateTypeName { get; set; }
    public string? UserName { get; set; }
    public bool IsSkipped { get; set; }

    public object? GetHeader(string key)
    {
      return Headers?.TryGetValue(key, out var value) == true ? value : null;
    }

    public void SetHeader(string key, object value)
    {
      if (Headers != null)
        Headers[key] = value;
    }
  }
}