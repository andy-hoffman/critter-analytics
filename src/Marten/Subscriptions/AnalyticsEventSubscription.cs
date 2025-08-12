using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;
using Marten;
using Marten.Events;
using Marten.Events.Daemon;
using Marten.Services;
using Marten.Subscriptions;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Monitoring;

namespace Critter.Analytics.Marten.Subscriptions;

/// <summary>
/// Marten subscription for capturing events into the analytics buffer
/// </summary>
public class AnalyticsEventSubscription : ISubscription
{
  private readonly IEventBuffer _buffer;
  private readonly ILogger<AnalyticsEventSubscription> _logger;
  private readonly IAnalyticsMetrics _metrics;
  private readonly bool _includeHeaders;
  
  public AnalyticsEventSubscription(
    IEventBuffer buffer,
    ILogger<AnalyticsEventSubscription> logger,
    IAnalyticsMetrics metrics,
    bool includeHeaders = true)
  {
    _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
    _includeHeaders = includeHeaders;
    SubscriptionName = "AnalyticsExport";
  }
  
  /// <summary>
  /// The subscription name used for tracking progress
  /// </summary>
  public string SubscriptionName { get; }
  
  /// <summary>
  /// Process a batch of events from Marten
  /// </summary>
  public Task<IChangeListener> ProcessEventsAsync(
    EventRange page,
    ISubscriptionController controller,
    IDocumentOperations operations,
    CancellationToken cancellation)
  {
    var processedCount = 0;
    var droppedCount = 0;
    
    try
    {
      foreach (var @event in page.Events)
      {
        cancellation.ThrowIfCancellationRequested();
        
        var buffered = CreateBufferedEvent(@event);
        
        if (_buffer.TryAdd(buffered))
        {
          processedCount++;
        }
        else
        {
          droppedCount++;
          _metrics.IncrementCounter("analytics.buffer.dropped");
          
          if (droppedCount == 1) // Log only first drop to avoid spam
          {
            _logger.LogWarning(
              "Buffer full, dropping events. First dropped: {EventId} ({EventType})",
              @event.Id, @event.EventTypeName);
          }
        }
      }
      
      if (processedCount > 0)
      {
        // Use IncrementCounter with value instead of RecordEventsCaptured
        _metrics.IncrementCounter("analytics.events.captured", processedCount);
        _logger.LogDebug(
          "Processed {ProcessedCount} events from sequence {FromSequence} to {ToSequence}",
          processedCount, page.SequenceFloor, page.SequenceCeiling);
      }
      
      if (droppedCount > 0)
      {
        _logger.LogWarning(
          "Dropped {DroppedCount} events due to buffer overflow",
          droppedCount);
      }
      
      return Task.FromResult<IChangeListener>(new AnalyticsChangeListener(_logger));
    }
    catch (OperationCanceledException)
    {
      _logger.LogInformation("Event processing cancelled");
      throw;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error processing events batch");
      _metrics.IncrementCounter("analytics.subscription.errors");
      throw;
    }
  }
  
  private BufferedEvent CreateBufferedEvent(dynamic @event)
  {
    Dictionary<string, object>? metadata = null;
    string? correlationId = null;
    string? causationId = null;
    
    // Process headers if configured
    if (_includeHeaders && @event.Headers != null)
    {
      try
      {
        var headers = @event.Headers as IDictionary<string, object>;
        if (headers != null && headers.Any())
        {
          metadata = new Dictionary<string, object>();
          
          foreach (var header in headers)
          {
            metadata[header.Key] = header.Value;
          }
          
          // Extract correlation/causation if present
          if (headers.TryGetValue("correlation_id", out var corrId))
          {
            correlationId = corrId?.ToString();
          }
          
          if (headers.TryGetValue("causation_id", out var causeId))
          {
            causationId = causeId?.ToString();
          }
        }
      }
      catch
      {
        // If headers processing fails, continue without them
      }
    }
    
    var buffered = new BufferedEvent
    {
      Event = @event.Data,
      StreamId = @event.StreamId.ToString(),
      StreamType = @event.EventTypeName ?? string.Empty,
      Timestamp = @event.Timestamp?.UtcDateTime ?? DateTime.UtcNow,
      SequenceNumber = @event.Sequence,
      EventId = @event.Id,
      Version = @event.Version,
      CorrelationId = correlationId,
      CausationId = causationId,
      Metadata = metadata
    };
    
    return buffered;
  }
  
  /// <summary>
  /// Clean up resources
  /// </summary>
  public ValueTask DisposeAsync()
  {
    _logger.LogInformation("Analytics event subscription disposed");
    return ValueTask.CompletedTask;
  }
}

/// <summary>
/// Change listener for the analytics subscription
/// </summary>
public class AnalyticsChangeListener : IChangeListener
{
  private readonly ILogger _logger;
  
  public AnalyticsChangeListener(ILogger logger)
  {
    _logger = logger;
  }
  
  /// <summary>
  /// Called after a unit of work is successfully committed
  /// </summary>
  public Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken cancellation)
  {
    // We don't need to do anything after commit for analytics
    return Task.CompletedTask;
  }
  
  /// <summary>
  /// Called before a unit of work is committed
  /// </summary>
  public Task BeforeCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken cancellation)
  {
    // We don't need to do anything before commit for analytics
    return Task.CompletedTask;
  }
}