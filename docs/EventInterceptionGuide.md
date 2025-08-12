# Marten 8.6.0 Event Interception Guide

This guide explains how to properly implement event interception in Marten 8.6.0 for the Critter.Analytics library.

## Key Points

1. **No IEventInterceptor**: Marten 8.6.0 does not have an `IEventInterceptor` interface
2. **Use IDocumentSessionListener**: This is the correct interface for intercepting document and event operations
3. **Event Access**: Events are accessed through `IChangeSet` in the `AfterCommitAsync` method

## Correct Interfaces

### IDocumentSessionListener
```csharp
public interface IDocumentSessionListener
{
    Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token);
    Task BeforeSaveChangesAsync(IDocumentSession session, CancellationToken token);
    void DocumentLoaded(object id, object document);
    void DocumentAddedForStorage(object id, object document);
}
```

### DocumentSessionListenerBase
```csharp
public abstract class DocumentSessionListenerBase : IDocumentSessionListener
{
    public virtual Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
        => Task.CompletedTask;
    
    public virtual Task BeforeSaveChangesAsync(IDocumentSession session, CancellationToken token)
        => Task.CompletedTask;
    
    public virtual void DocumentLoaded(object id, object document) { }
    public virtual void DocumentAddedForStorage(object id, object document) { }
}
```

## Event Data Access

In Marten 8.6.0, event data is accessed through the `IChangeSet` parameter in `AfterCommitAsync`:

```csharp
public override async Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
{
    // Get all stream actions from the changeset
    foreach (var streamAction in commit.GetEvents())
    {
        var streamId = streamAction.Id;        // Guid
        var streamKey = streamAction.Key;      // object (string/guid)
        var aggregateType = streamAction.AggregateType; // Type
        
        foreach (var eventData in streamAction.Events)
        {
            var eventId = eventData.Id;         // Guid
            var eventType = eventData.EventType; // Type
            var data = eventData.Data;          // object (the actual event)
            var version = eventData.Version;    // long
            var sequence = eventData.Sequence;  // long
            var timestamp = eventData.Timestamp; // DateTimeOffset
            var headers = eventData.Headers;    // Dictionary<string, object>
        }
    }
}
```

## Registration Patterns

### Pattern 1: Service Provider Factory
```csharp
services.AddMarten(serviceProvider =>
{
    var options = new StoreOptions();
    options.Connection(connectionString);
    
    // Enable metadata tracking
    options.Events.MetadataConfig.CorrelationIdEnabled = true;
    options.Events.MetadataConfig.CausationIdEnabled = true;
    options.Events.MetadataConfig.HeadersEnabled = true;
    
    // Register listener
    var listener = serviceProvider.GetRequiredService<AnalyticsEventListener>();
    options.Listeners.Add(listener);
    
    return options;
});
```

### Pattern 2: Extension Method
```csharp
services.AddMarten(connectionString)
    .AddDocumentSessionListener<AnalyticsEventListener>();
```

## Event Metadata

Marten 8.6.0 provides rich event metadata when properly configured:

```csharp
// Enable in StoreOptions
options.Events.MetadataConfig.CorrelationIdEnabled = true;
options.Events.MetadataConfig.CausationIdEnabled = true;
options.Events.MetadataConfig.HeadersEnabled = true;

// Access in session
_session.SetHeader("correlation-id", correlationId);
_session.CorrelationId = correlationId;
_session.CausationId = causationId;
```

## Implementation Architecture

```
Application Layer
    ↓ (Events appended to session)
Marten Document Session
    ↓ (SaveChangesAsync called)
AnalyticsEventListener.AfterCommitAsync
    ↓ (Events captured from IChangeSet)
IEventBuffer (Real-time buffering)
    ↓ (Batching and processing)
RealTimeExportService
    ↓ (Export to Parquet files)
Cloud Storage (S3, Azure, GCS)
```

## Error Handling

The listener should never throw exceptions that could break the main transaction:

```csharp
public override async Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
{
    try
    {
        // Event capture logic
    }
    catch (Exception ex)
    {
        // Log but don't throw - don't break the main transaction
        _logger.LogError(ex, "Error capturing events for analytics");
    }
}
```

## Testing

```csharp
[Test]
public async Task Should_Capture_Events_In_Listener()
{
    // Arrange
    var listener = new AnalyticsEventListener(mockEventBuffer, mockLogger);
    
    // Act
    using var session = store.OpenSession();
    session.Listeners.Add(listener);
    session.Events.Append(streamId, new TestEvent());
    await session.SaveChangesAsync();
    
    // Assert
    mockEventBuffer.Verify(x => x.TryAdd(It.IsAny<BufferedEvent>()), Times.Once);
}
```

## Performance Considerations

1. **Non-blocking**: The listener should not block the main transaction
2. **Memory efficient**: Use bounded buffers to prevent memory issues
3. **Error isolation**: Never let listener errors affect the main operation
4. **Batching**: Process events in batches for better throughput

## Common Pitfalls

1. ❌ Looking for `IEventInterceptor` - it doesn't exist
2. ❌ Trying to access `IEvent` directly - use `IChangeSet` instead  
3. ❌ Throwing exceptions from listener - will break transactions
4. ❌ Accessing `IEventStream<TAggregate>` - use the changeset pattern
5. ❌ Blocking operations in listener - use async/await properly

## Migration from Older Versions

If migrating from older Marten versions:
- Replace `IEventInterceptor` with `IDocumentSessionListener`
- Use `AfterCommitAsync` instead of `InterceptAsync` 
- Access events through `IChangeSet.GetEvents()` instead of `IEventStream`
- Update event property access patterns