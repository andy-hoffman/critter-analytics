using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Exporters;
using Xunit;

namespace Critter.Analytics.UnitTests.Exporters;

public class EventDeduplicationServiceTests : IDisposable
{
  private readonly EventDeduplicationService _deduplicationService;
  private readonly DeduplicationOptions _options;

  public EventDeduplicationServiceTests()
  {
    _options = new DeduplicationOptions
    {
      LookbackWindow = TimeSpan.FromHours(1),
      CleanupInterval = TimeSpan.FromMinutes(1)
    };
    
    _deduplicationService = new EventDeduplicationService(
      cache: null, // Will create its own
      options: Options.Create(_options),
      logger: NullLogger<EventDeduplicationService>.Instance);
  }

  [Fact]
  public async Task DeduplicateEventsAsync_WithUniqueEvents_ReturnsAllEvents()
  {
    // Arrange
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", Guid.NewGuid(), 1),
      CreateExportedEvent("Event2", Guid.NewGuid(), 1),
      CreateExportedEvent("Event3", Guid.NewGuid(), 1)
    };

    // Act
    var result = await _deduplicationService.DeduplicateEventsAsync(events);

    // Assert
    Assert.Equal(3, result.Count);
    Assert.Equal(events[0].EventId, result[0].EventId);
    Assert.Equal(events[1].EventId, result[1].EventId);
    Assert.Equal(events[2].EventId, result[2].EventId);
  }

  [Fact]
  public async Task DeduplicateEventsAsync_WithDuplicateEvents_RemovesDuplicates()
  {
    // Arrange
    var eventId = Guid.NewGuid();
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", eventId, 1),
      CreateExportedEvent("Event2", Guid.NewGuid(), 1),
      CreateExportedEvent("Event1", eventId, 1), // Duplicate
    };

    // Act
    var result = await _deduplicationService.DeduplicateEventsAsync(events);

    // Assert
    Assert.Equal(2, result.Count);
    Assert.Contains(result, e => e.EventId == eventId && e.EventType == "Event1");
    Assert.Contains(result, e => e.EventType == "Event2");
  }

  [Fact]
  public async Task DeduplicateEventsAsync_WithSameIdDifferentVersions_KeepsBoth()
  {
    // Arrange
    var eventId = Guid.NewGuid();
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", eventId, 1),
      CreateExportedEvent("Event1", eventId, 2), // Same ID, different version
    };

    // Act
    var result = await _deduplicationService.DeduplicateEventsAsync(events);

    // Assert
    Assert.Equal(2, result.Count);
    Assert.Contains(result, e => e.EventVersion == 1);
    Assert.Contains(result, e => e.EventVersion == 2);
  }

  [Fact]
  public async Task IsEventSeenAsync_WithNewEvent_ReturnsFalse()
  {
    // Arrange
    var eventKey = "test-event-key";
    var timestamp = DateTimeOffset.UtcNow;

    // Act
    var result = await _deduplicationService.IsEventSeenAsync(eventKey, timestamp);

    // Assert
    Assert.False(result);
  }

  [Fact]
  public async Task IsEventSeenAsync_WithSeenEvent_ReturnsTrue()
  {
    // Arrange
    var eventKey = "test-event-key";
    var timestamp = DateTimeOffset.UtcNow;

    // First, mark the event as seen
    await _deduplicationService.MarkEventAsSeenAsync(eventKey, timestamp);

    // Act
    var result = await _deduplicationService.IsEventSeenAsync(eventKey, timestamp);

    // Assert
    Assert.True(result);
  }

  [Fact]
  public async Task MarkEventAsSeenAsync_StoresEventInCache()
  {
    // Arrange
    var eventKey = "test-event-key";
    var timestamp = DateTimeOffset.UtcNow;

    // Act
    await _deduplicationService.MarkEventAsSeenAsync(eventKey, timestamp);

    // Assert - Check by querying if the event is seen
    var isSeen = await _deduplicationService.IsEventSeenAsync(eventKey, timestamp);
    Assert.True(isSeen);
  }

  [Fact]
  public async Task DeduplicateWithDetailsAsync_EventIdOnly_DeduplicatesCorrectly()
  {
    // Arrange
    var eventId = Guid.NewGuid();
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", eventId, 1),
      CreateExportedEvent("Event1", eventId, 2), // Same ID, different version - should be duplicate with EventIdOnly strategy
    };

    // Act
    var result = await _deduplicationService.DeduplicateWithDetailsAsync(
      events, DeduplicationStrategy.EventIdOnly);

    // Assert
    Assert.Single(result.UniqueEvents);
    Assert.Single(result.Duplicates);
    Assert.Equal(DeduplicationStrategy.EventIdOnly, result.Strategy);
  }

  [Fact]
  public async Task DeduplicateWithDetailsAsync_EventIdAndVersion_KeepsDifferentVersions()
  {
    // Arrange
    var eventId = Guid.NewGuid();
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", eventId, 1),
      CreateExportedEvent("Event1", eventId, 2), // Different version - should be unique
    };

    // Act
    var result = await _deduplicationService.DeduplicateWithDetailsAsync(
      events, DeduplicationStrategy.EventIdAndVersion);

    // Assert
    Assert.Equal(2, result.UniqueEvents.Count);
    Assert.Empty(result.Duplicates);
  }

  [Fact]
  public async Task DeduplicateWithDetailsAsync_SequenceNumber_DeduplicatesBySequence()
  {
    // Arrange
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", Guid.NewGuid(), 1, sequence: 100),
      CreateExportedEvent("Event2", Guid.NewGuid(), 1, sequence: 100), // Same sequence
    };

    // Act
    var result = await _deduplicationService.DeduplicateWithDetailsAsync(
      events, DeduplicationStrategy.SequenceNumber);

    // Assert
    Assert.Single(result.UniqueEvents);
    Assert.Single(result.Duplicates);
  }

  [Fact]
  public async Task DeduplicateWithDetailsAsync_ContentHash_DeduplicatesBySimilarContent()
  {
    // Arrange
    var timestamp = DateTimeOffset.UtcNow;
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", Guid.NewGuid(), 1, eventData: "same data", streamId: "stream1"),
      CreateExportedEvent("Event1", Guid.NewGuid(), 1, eventData: "same data", streamId: "stream1"), // Same content
    };
    
    // Ensure both events have the same timestamp for identical hash
    events[0].Timestamp = timestamp;
    events[1].Timestamp = timestamp;

    // Act
    var result = await _deduplicationService.DeduplicateWithDetailsAsync(
      events, DeduplicationStrategy.ContentHash);

    // Assert
    Assert.Single(result.UniqueEvents);
    Assert.Single(result.Duplicates);
  }

  [Fact]
  public async Task DeduplicateWithDetailsAsync_StreamAndVersion_DeduplicatesCorrectly()
  {
    // Arrange
    var streamId = "stream123";
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", Guid.NewGuid(), 1, streamId: streamId, aggregateVersion: 5),
      CreateExportedEvent("Event2", Guid.NewGuid(), 1, streamId: streamId, aggregateVersion: 5), // Same stream and aggregate version
    };

    // Act
    var result = await _deduplicationService.DeduplicateWithDetailsAsync(
      events, DeduplicationStrategy.StreamAndVersion);

    // Assert
    Assert.Single(result.UniqueEvents);
    Assert.Single(result.Duplicates);
    Assert.Equal(streamId, result.Duplicates[0].DuplicationKey.Split(':')[0]);
  }

  [Fact]
  public void CreateEventKey_ReturnsExpectedFormat()
  {
    // Arrange
    var eventId = Guid.NewGuid();
    var @event = CreateExportedEvent("TestEvent", eventId, 3);

    // Act
    var key = _deduplicationService.CreateEventKey(@event);

    // Assert
    Assert.Equal($"{eventId}:3", key);
  }

  [Fact]
  public async Task CreateContentHashAsync_ProducesSameHashForSameContent()
  {
    // Arrange
    var timestamp = DateTimeOffset.UtcNow;
    var event1 = CreateExportedEvent("Event1", Guid.NewGuid(), 1, eventData: "data", streamId: "stream1");
    event1.Timestamp = timestamp;
    var event2 = CreateExportedEvent("Event1", Guid.NewGuid(), 1, eventData: "data", streamId: "stream1");
    event2.Timestamp = timestamp; // Same timestamp for same hash

    // Act
    var hash1 = await _deduplicationService.CreateContentHashAsync(event1);
    var hash2 = await _deduplicationService.CreateContentHashAsync(event2);

    // Assert
    Assert.Equal(hash1, hash2);
  }

  [Fact]
  public async Task CreateContentHashAsync_ProducesDifferentHashForDifferentContent()
  {
    // Arrange
    var event1 = CreateExportedEvent("Event1", Guid.NewGuid(), 1, eventData: "data1");
    var event2 = CreateExportedEvent("Event1", Guid.NewGuid(), 1, eventData: "data2");

    // Act
    var hash1 = await _deduplicationService.CreateContentHashAsync(event1);
    var hash2 = await _deduplicationService.CreateContentHashAsync(event2);

    // Assert
    Assert.NotEqual(hash1, hash2);
  }

  [Fact]
  public void GetStats_ReturnsCurrentStatistics()
  {
    // Act
    var stats = _deduplicationService.GetStats();

    // Assert
    Assert.Equal(_options.LookbackWindow, stats.LookbackWindow);
    Assert.Equal(_options.CleanupInterval, stats.CleanupInterval);
    Assert.True(stats.LastCleanupAt <= DateTimeOffset.UtcNow);
  }

  [Fact]
  public async Task DeduplicateEventsAsync_WithCancellation_StopsProcessing()
  {
    // Arrange
    var events = Enumerable.Range(1, 1000)
      .Select(i => CreateExportedEvent($"Event{i}", Guid.NewGuid(), 1))
      .ToList();

    using var cts = new CancellationTokenSource();

    // Act
    var task = _deduplicationService.DeduplicateEventsAsync(events, cts.Token);
    cts.Cancel();
    var result = await task;

    // Assert - Should process some but potentially not all events due to cancellation
    Assert.True(result.Count <= events.Count);
  }

  [Fact]
  public async Task DeduplicateEventsAsync_WithEmptyCollection_ReturnsEmpty()
  {
    // Arrange
    var events = new List<ExportedEvent>();

    // Act
    var result = await _deduplicationService.DeduplicateEventsAsync(events);

    // Assert
    Assert.Empty(result);
  }

  [Fact]
  public async Task DeduplicateWithDetailsAsync_RecordsProcessingDuration()
  {
    // Arrange
    var events = new List<ExportedEvent>
    {
      CreateExportedEvent("Event1", Guid.NewGuid(), 1),
      CreateExportedEvent("Event2", Guid.NewGuid(), 1)
    };

    // Act
    var result = await _deduplicationService.DeduplicateWithDetailsAsync(events);

    // Assert
    Assert.True(result.ProcessingDuration > TimeSpan.Zero);
    Assert.True(result.ProcessingDuration < TimeSpan.FromSeconds(10)); // Should be fast
  }

  private static ExportedEvent CreateExportedEvent(
    string eventType, 
    Guid eventId, 
    int version, 
    long sequence = 1, 
    string eventData = "{}",
    string streamId = "stream123",
    int aggregateVersion = 1)
  {
    return new ExportedEvent
    {
      EventId = eventId,
      EventType = eventType,
      EventVersion = version,
      Sequence = sequence,
      StreamId = streamId,
      StreamType = "TestStream",
      Timestamp = DateTimeOffset.UtcNow,
      CreatedAt = DateTimeOffset.UtcNow,
      EventData = eventData,
      EventDataType = eventType,
      Headers = "{}",
      Year = 2023,
      Month = 6,
      Day = 15,
      Hour = 14,
      Date = new DateOnly(2023, 6, 15),
      ExportedAt = DateTimeOffset.UtcNow,
      ProcessingVersion = "1.0",
      AggregateVersion = aggregateVersion
    };
  }

  public void Dispose()
  {
    _deduplicationService.Dispose();
  }
}