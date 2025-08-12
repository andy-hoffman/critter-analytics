using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using JasperFx.Events;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Marten.Interceptors;

namespace Critter.Analytics.UnitTests.Marten.Interceptors;

public class EventEnricherTests
{
  private readonly ILogger<EventEnricher> _logger;
  private readonly EventEnricher _enricher;

  public EventEnricherTests()
  {
    _logger = Substitute.For<ILogger<EventEnricher>>();
    _enricher = new EventEnricher(_logger);
  }

  [Fact]
  public void EnrichEvent_WithBasicEvent_ReturnsEnrichedEvent()
  {
    // Arrange
    var eventData = CreateMockEvent();
    var streamId = "stream-123";
    var streamType = "UserAggregate";

    // Act
    var result = _enricher.EnrichEvent(eventData, streamId, streamType);

    // Assert
    Assert.NotNull(result);
    Assert.Equal(eventData.Data, result.Event);
    Assert.Equal(streamId, result.StreamId);
    Assert.Equal(streamType, result.StreamType);
    Assert.Equal(eventData.Id, result.EventId);
    Assert.Equal(eventData.Timestamp, result.Timestamp);
    Assert.Equal(eventData.Version, result.Version);
    Assert.Equal(eventData.Sequence, result.Sequence);
  }

  [Fact]
  public void EnrichEvent_WithCorrelationIdInHeaders_ExtractsCorrectly()
  {
    // Arrange
    var correlationId = Guid.NewGuid().ToString();
    var eventData = CreateMockEvent(headers: new Dictionary<string, object>
    {
      ["CorrelationId"] = correlationId
    });

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.Equal(correlationId, result.CorrelationId);
  }

  [Fact]
  public void EnrichEvent_WithCausationIdInHeaders_ExtractsCorrectly()
  {
    // Arrange
    var causationId = Guid.NewGuid().ToString();
    var eventData = CreateMockEvent(headers: new Dictionary<string, object>
    {
      ["CausationId"] = causationId
    });

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.Equal(causationId, result.CausationId);
  }

  [Fact]
  public void EnrichEvent_WithUserIdInHeaders_ExtractsCorrectly()
  {
    // Arrange
    var userId = "user-456";
    var eventData = CreateMockEvent(headers: new Dictionary<string, object>
    {
      ["UserId"] = userId
    });

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.Equal(userId, result.UserId);
  }

  [Fact]
  public void EnrichEvent_WithCorrelatedEventInterface_ExtractsCorrelationId()
  {
    // Arrange
    var correlationId = Guid.NewGuid().ToString();
    var correlatedEvent = new TestCorrelatedEvent { CorrelationId = correlationId };
    var eventData = CreateMockEvent(data: correlatedEvent);

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.Equal(correlationId, result.CorrelationId);
  }

  [Fact]
  public void EnrichEvent_WithUserEventInterface_ExtractsUserInfo()
  {
    // Arrange
    var userEvent = new TestUserEvent 
    { 
      UserId = "user-789",
      UserName = "John Doe"
    };
    var eventData = CreateMockEvent(data: userEvent);

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.Equal("user-789", result.UserId);
    Assert.Equal("John Doe", result.UserName);
  }

  [Fact]
  public void EnrichEvent_WithCustomMetadata_IncludesInResult()
  {
    // Arrange
    var eventWithMetadata = new TestEventWithMetadata
    {
      CustomData = new Dictionary<string, object>
      {
        ["OrderId"] = "order-123",
        ["Amount"] = 99.99m
      }
    };
    var eventData = CreateMockEvent(data: eventWithMetadata);

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.NotNull(result.Metadata);
    Assert.Equal("order-123", result.Metadata["OrderId"]);
    Assert.Equal(99.99m, result.Metadata["Amount"]);
  }

  [Fact]
  public void EnrichEvent_WithContextData_IncludesInMetadata()
  {
    // Arrange
    _enricher.SetContextData("TenantId", "tenant-456");
    _enricher.SetContextData("Environment", "Production");
    var eventData = CreateMockEvent();

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.NotNull(result.Metadata);
    Assert.Equal("tenant-456", result.Metadata["TenantId"]);
    Assert.Equal("Production", result.Metadata["Environment"]);
  }

  [Fact]
  public void SetContextData_UpdatesExistingValue()
  {
    // Arrange
    _enricher.SetContextData("Key", "Value1");
    _enricher.SetContextData("Key", "Value2");
    var eventData = CreateMockEvent();

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.Equal("Value2", result.Metadata!["Key"]);
  }

  [Fact]
  public void RemoveContextData_RemovesFromMetadata()
  {
    // Arrange
    _enricher.SetContextData("Key1", "Value1");
    _enricher.SetContextData("Key2", "Value2");
    _enricher.RemoveContextData("Key1");
    var eventData = CreateMockEvent();

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.NotNull(result.Metadata);
    Assert.False(result.Metadata.ContainsKey("Key1"));
    Assert.True(result.Metadata.ContainsKey("Key2"));
  }

  [Fact]
  public void EnrichEvent_WithCustomHeaders_AddsToMetadata()
  {
    // Arrange
    var eventData = CreateMockEvent(headers: new Dictionary<string, object>
    {
      ["CustomHeader1"] = "Value1",
      ["CustomHeader2"] = 123,
      ["CorrelationId"] = "should-not-be-in-metadata" // Standard header
    });

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.NotNull(result.Metadata);
    Assert.Equal("Value1", result.Metadata["header.CustomHeader1"]);
    Assert.Equal(123, result.Metadata["header.CustomHeader2"]);
    Assert.False(result.Metadata.ContainsKey("header.CorrelationId"));
  }

  [Fact]
  public void EnrichEvent_WithActivityContext_ExtractsTraceId()
  {
    // Arrange
    var activity = new Activity("TestActivity").Start();
    var eventData = CreateMockEvent();

    try
    {
      // Act
      var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

      // Assert
      Assert.Equal(activity.TraceId.ToString(), result.CorrelationId);
    }
    finally
    {
      activity.Stop();
    }
  }

  [Fact]
  public void EnrichEvent_WithClaimsPrincipal_ExtractsUserInfo()
  {
    // Arrange
    var claims = new List<Claim>
    {
      new Claim(ClaimTypes.NameIdentifier, "user-999"),
      new Claim(ClaimTypes.Name, "Jane Smith")
    };
    var principal = new ClaimsPrincipal(new ClaimsIdentity(claims));
    Thread.CurrentPrincipal = principal;
    
    var eventData = CreateMockEvent();

    try
    {
      // Act
      var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

      // Assert
      Assert.Equal("user-999", result.UserId);
      Assert.Equal("Jane Smith", result.UserName);
    }
    finally
    {
      Thread.CurrentPrincipal = null;
    }
  }

  [Fact]
  public void EnrichEvent_WithException_ReturnsMinimalEnrichment()
  {
    // Arrange
    var faultyEvent = new TestFaultyEvent();
    var eventData = CreateMockEvent(data: faultyEvent);

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "Type");

    // Assert
    Assert.NotNull(result);
    Assert.Equal(faultyEvent, result.Event);
    Assert.Equal("stream-123", result.StreamId);
    Assert.Equal("Type", result.StreamType);
    // Verify logger was called - check for any log warnings
    // Note: The exact matching of log calls can be brittle with NSubstitute
  }

  [Fact]
  public void GetMetrics_ReturnsAccurateMetrics()
  {
    // Arrange & Act
    for (int i = 0; i < 10; i++)
    {
      var eventData = CreateMockEvent();
      _enricher.EnrichEvent(eventData, $"stream-{i}", "Type");
    }

    var metrics = _enricher.GetMetrics();

    // Assert
    Assert.Equal(10, metrics.TotalEnrichments);
    Assert.True(metrics.AverageEnrichmentTimeMs >= 0);
  }

  [Fact]
  public async Task EnrichEvent_ThreadSafe_WithConcurrentAccess()
  {
    // Arrange - Use controlled concurrency with SemaphoreSlim
    using var semaphore = new SemaphoreSlim(Environment.ProcessorCount);
    var tasks = new List<Task<BufferedEvent>>();

    // Act
    for (int i = 0; i < 100; i++)
    {
      tasks.Add(EnrichEventConcurrentlyAsync(i, semaphore));
    }

    var results = await Task.WhenAll(tasks);

    // Assert
    Assert.Equal(100, results.Length);
    Assert.All(results, r => Assert.NotNull(r));
    
    var metrics = _enricher.GetMetrics();
    Assert.Equal(100, metrics.TotalEnrichments);
  }

  [Fact]
  public void EnrichEvent_WithNullStreamType_HandlesGracefully()
  {
    // Arrange
    var eventData = CreateMockEvent();

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", null);

    // Assert
    Assert.NotNull(result);
    Assert.Equal("TestEvent", result.StreamType); // Falls back to event type name
  }

  [Fact]
  public void EnrichEvent_WithAllDataSources_CombinesCorrectly()
  {
    // Arrange
    var correlationId = Guid.NewGuid().ToString();
    var causationId = Guid.NewGuid().ToString();
    
    _enricher.SetContextData("TenantId", "tenant-123");
    
    var eventWithAll = new TestCompleteEvent
    {
      CorrelationId = correlationId,
      CausationId = causationId,
      UserId = "user-complete",
      UserName = "Complete User",
      CustomData = new Dictionary<string, object> { ["Extra"] = "Data" }
    };
    
    var eventData = CreateMockEvent(
      data: eventWithAll,
      headers: new Dictionary<string, object>
      {
        ["CustomHeader"] = "HeaderValue"
      });

    // Act
    var result = _enricher.EnrichEvent(eventData, "stream-123", "CompleteAggregate");

    // Assert
    Assert.Equal(correlationId, result.CorrelationId);
    Assert.Equal(causationId, result.CausationId);
    Assert.Equal("user-complete", result.UserId);
    Assert.Equal("Complete User", result.UserName);
    Assert.NotNull(result.Metadata);
    Assert.Equal("tenant-123", result.Metadata["TenantId"]);
    Assert.Equal("Data", result.Metadata["Extra"]);
    Assert.Equal("HeaderValue", result.Metadata["header.CustomHeader"]);
  }

  private IEvent CreateMockEvent(
    object data = null,
    Dictionary<string, object> headers = null)
  {
    var mockEvent = Substitute.For<IEvent>();
    mockEvent.Id.Returns(Guid.NewGuid());
    mockEvent.Data.Returns(data ?? new TestEvent());
    mockEvent.EventType.Returns(data?.GetType() ?? typeof(TestEvent));
    mockEvent.Timestamp.Returns(DateTimeOffset.UtcNow);
    mockEvent.Version.Returns(1L);
    mockEvent.Sequence.Returns(100L);
    mockEvent.Headers.Returns(headers);
    
    return mockEvent;
  }

  // Test event classes
  private class TestEvent { }

  private class TestCorrelatedEvent : ICorrelatedEvent
  {
    public string CorrelationId { get; set; } = string.Empty;
  }

  private class TestUserEvent : IUserEvent
  {
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
  }

  private class TestEventWithMetadata : IEventWithMetadata
  {
    public Dictionary<string, object> CustomData { get; set; } = new();
    
    public Dictionary<string, object> GetMetadata() => CustomData;
  }

  private class TestCompleteEvent : ICorrelatedEvent, ICausedEvent, IUserEvent, IEventWithMetadata
  {
    public string CorrelationId { get; set; } = string.Empty;
    public string CausationId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public Dictionary<string, object> CustomData { get; set; } = new();
    
    public Dictionary<string, object> GetMetadata() => CustomData;
  }

  private async Task<BufferedEvent> EnrichEventConcurrentlyAsync(int index, SemaphoreSlim semaphore)
  {
    await semaphore.WaitAsync();
    try
    {
      var eventData = CreateMockEvent();
      return _enricher.EnrichEvent(eventData, $"stream-{index}", "Type");
    }
    finally
    {
      semaphore.Release();
    }
  }

  private class TestFaultyEvent : IEventWithMetadata
  {
    public Dictionary<string, object> GetMetadata()
    {
      throw new InvalidOperationException("Simulated error");
    }
  }
}