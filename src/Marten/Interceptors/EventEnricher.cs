using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Claims;
using JasperFx.Events;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Marten.Interceptors;

/// <summary>
/// Service for enriching events with additional metadata for analytics
/// </summary>
public class EventEnricher
{
  private readonly ILogger<EventEnricher> _logger;
  private readonly ConcurrentDictionary<string, object> _contextData = new();
  
  // Performance metrics
  private long _totalEnrichments;
  private long _totalEnrichmentTime; // in ticks

  public EventEnricher(ILogger<EventEnricher> logger)
  {
    _logger = logger;
  }

  /// <summary>
  /// Enriches an event with metadata for analytics capture
  /// </summary>
  public virtual BufferedEvent EnrichEvent(IEvent eventData, string streamId, string? streamType)
  {
    // Guard against null event data
    if (eventData == null)
    {
      _logger.LogWarning("Null event data provided for stream {StreamId}, creating minimal event", streamId);
      return new BufferedEvent
      {
        Event = new object(), // Use empty object instead of null
        StreamId = streamId,
        StreamType = streamType ?? "Unknown",
        Timestamp = DateTimeOffset.UtcNow,
        EventId = Guid.Empty,
        EventType = "Unknown",
        Version = 0,
        Sequence = 0
      };
    }
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      var enrichedEvent = new BufferedEvent
      {
        Event = eventData.Data,
        StreamId = streamId,
        StreamType = streamType ?? eventData.EventType?.Name ?? "Unknown",
        Timestamp = eventData.Timestamp,
        
        // Marten event metadata
        EventId = eventData.Id,
        EventType = eventData.EventType?.Name ?? eventData.Data?.GetType().Name ?? "Unknown",
        Version = eventData.Version,
        Sequence = eventData.Sequence,
        
        // Correlation and causation tracking
        CorrelationId = ExtractCorrelationId(eventData),
        CausationId = ExtractCausationId(eventData),
        
        // User context
        UserId = ExtractUserId(eventData),
        UserName = ExtractUserName(eventData),
        
        // Custom metadata
        Metadata = ExtractCustomMetadata(eventData)
      };

      return enrichedEvent;
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Error enriching event {EventType} for stream {StreamId}, using minimal enrichment", 
        eventData?.EventType?.Name ?? "Unknown", streamId);
      
      // Return a minimal enriched event on error
      return new BufferedEvent
      {
        Event = eventData?.Data ?? new object(),
        StreamId = streamId,
        StreamType = streamType ?? "Unknown",
        Timestamp = eventData?.Timestamp ?? DateTimeOffset.UtcNow,
        EventId = eventData?.Id ?? Guid.Empty,
        EventType = eventData?.EventType?.Name ?? "Unknown",
        Version = eventData?.Version ?? 0,
        Sequence = eventData?.Sequence ?? 0
      };
    }
    finally
    {
      stopwatch.Stop();
      RecordPerformanceMetrics(stopwatch.ElapsedTicks);
    }
  }

  /// <summary>
  /// Sets context data that will be included in enriched events
  /// </summary>
  public void SetContextData(string key, object value)
  {
    _contextData.AddOrUpdate(key, value, (_, _) => value);
  }

  /// <summary>
  /// Removes context data
  /// </summary>
  public void RemoveContextData(string key)
  {
    _contextData.TryRemove(key, out _);
  }

  /// <summary>
  /// Gets current performance metrics
  /// </summary>
  public EnrichmentMetrics GetMetrics()
  {
    return new EnrichmentMetrics
    {
      TotalEnrichments = Interlocked.Read(ref _totalEnrichments),
      AverageEnrichmentTimeMs = _totalEnrichments > 0 
        ? (double)Interlocked.Read(ref _totalEnrichmentTime) / _totalEnrichments / TimeSpan.TicksPerMillisecond
        : 0,
      ContextDataCount = _contextData.Count
    };
  }

  private string? ExtractCorrelationId(IEvent eventData)
  {
    // Try different sources for correlation ID
    if (eventData.Headers?.TryGetValue("CorrelationId", out var correlationId) == true)
    {
      return correlationId?.ToString();
    }

    if (eventData.Headers?.TryGetValue("correlation-id", out var correlationIdLower) == true)
    {
      return correlationIdLower?.ToString();
    }

    // Check if the event implements a correlation interface
    if (eventData.Data is ICorrelatedEvent correlatedEvent)
    {
      return correlatedEvent.CorrelationId;
    }

    // Check Activity for distributed tracing
    var activity = Activity.Current;
    if (activity != null)
    {
      return activity.TraceId.ToString();
    }

    return null;
  }

  private string? ExtractCausationId(IEvent eventData)
  {
    if (eventData.Headers?.TryGetValue("CausationId", out var causationId) == true)
    {
      return causationId?.ToString();
    }

    if (eventData.Headers?.TryGetValue("causation-id", out var causationIdLower) == true)
    {
      return causationIdLower?.ToString();
    }

    // Check if the event implements a causation interface
    if (eventData.Data is ICausedEvent causedEvent)
    {
      return causedEvent.CausationId;
    }

    return null;
  }

  private string? ExtractUserId(IEvent eventData)
  {
    // Check headers first
    if (eventData.Headers?.TryGetValue("UserId", out var userId) == true)
    {
      return userId?.ToString();
    }

    // Check claims principal
    if (Thread.CurrentPrincipal is ClaimsPrincipal claimsPrincipal)
    {
      var userIdClaim = claimsPrincipal.FindFirst(ClaimTypes.NameIdentifier) 
        ?? claimsPrincipal.FindFirst("sub")
        ?? claimsPrincipal.FindFirst("user_id");
      
      if (userIdClaim != null)
      {
        return userIdClaim.Value;
      }
    }

    // Check if event has user information
    if (eventData.Data is IUserEvent userEvent)
    {
      return userEvent.UserId;
    }

    return null;
  }

  private string? ExtractUserName(IEvent eventData)
  {
    // Check headers first
    if (eventData.Headers?.TryGetValue("UserName", out var userName) == true)
    {
      return userName?.ToString();
    }

    // Check claims principal
    if (Thread.CurrentPrincipal is ClaimsPrincipal claimsPrincipal)
    {
      var userNameClaim = claimsPrincipal.FindFirst(ClaimTypes.Name)
        ?? claimsPrincipal.FindFirst("name")
        ?? claimsPrincipal.FindFirst("preferred_username");
      
      if (userNameClaim != null)
      {
        return userNameClaim.Value;
      }
    }

    // Check if event has user information
    if (eventData.Data is IUserEvent userEvent)
    {
      return userEvent.UserName;
    }

    return null;
  }

  private Dictionary<string, object>? ExtractCustomMetadata(IEvent eventData)
  {
    var metadata = new Dictionary<string, object>();

    // Add context data
    foreach (var kvp in _contextData)
    {
      metadata[kvp.Key] = kvp.Value;
    }

    // Add any custom headers (excluding standard ones)
    if (eventData.Headers != null)
    {
      var standardHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
      {
        "CorrelationId", "correlation-id", "CausationId", "causation-id",
        "UserId", "UserName", "ContentType", "MessageId"
      };

      foreach (var header in eventData.Headers)
      {
        if (!standardHeaders.Contains(header.Key) && header.Value != null)
        {
          metadata[$"header.{header.Key}"] = header.Value;
        }
      }
    }

    // Add event-specific metadata if the event supports it
    if (eventData.Data is IEventWithMetadata eventWithMetadata)
    {
      var eventMetadata = eventWithMetadata.GetMetadata();
      foreach (var kvp in eventMetadata)
      {
        metadata[kvp.Key] = kvp.Value;
      }
    }

    return metadata.Any() ? metadata : null;
  }

  private void RecordPerformanceMetrics(long elapsedTicks)
  {
    Interlocked.Increment(ref _totalEnrichments);
    Interlocked.Add(ref _totalEnrichmentTime, elapsedTicks);
  }
}

/// <summary>
/// Interface for events that carry correlation information
/// </summary>
public interface ICorrelatedEvent
{
  string? CorrelationId { get; }
}

/// <summary>
/// Interface for events that carry causation information
/// </summary>
public interface ICausedEvent
{
  string? CausationId { get; }
}

/// <summary>
/// Interface for events that carry user information
/// </summary>
public interface IUserEvent
{
  string? UserId { get; }
  string? UserName { get; }
}

/// <summary>
/// Interface for events that provide custom metadata
/// </summary>
public interface IEventWithMetadata
{
  Dictionary<string, object> GetMetadata();
}

/// <summary>
/// Performance metrics for event enrichment
/// </summary>
public class EnrichmentMetrics
{
  public long TotalEnrichments { get; set; }
  public double AverageEnrichmentTimeMs { get; set; }
  public int ContextDataCount { get; set; }
}