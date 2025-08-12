using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Service for deduplicating events during export operations
/// </summary>
public class EventDeduplicationService : IDisposable
{
  private readonly IMemoryCache _cache;
  private readonly DeduplicationOptions _options;
  private readonly ILogger<EventDeduplicationService> _logger;
  private readonly ConcurrentDictionary<string, DateTimeOffset> _seenEvents;
  private readonly Timer _cleanupTimer;
  private bool _disposed = false;

  public EventDeduplicationService(
    IMemoryCache? cache = null,
    IOptions<DeduplicationOptions>? options = null,
    ILogger<EventDeduplicationService>? logger = null)
  {
    _cache = cache ?? new MemoryCache(new MemoryCacheOptions
    {
      SizeLimit = 100_000,
      CompactionPercentage = 0.25
    });
    _options = options?.Value ?? new DeduplicationOptions();
    _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<EventDeduplicationService>.Instance;
    _seenEvents = new ConcurrentDictionary<string, DateTimeOffset>();

    // Start cleanup timer
    _cleanupTimer = new Timer(CleanupExpiredEntries, null, 
      _options.CleanupInterval, _options.CleanupInterval);

    _logger.LogInformation("EventDeduplicationService initialized with lookback window {LookbackWindow}", 
      _options.LookbackWindow);
  }

  /// <summary>
  /// Remove duplicate events from a collection
  /// </summary>
  public async Task<IList<ExportedEvent>> DeduplicateEventsAsync(
    IEnumerable<ExportedEvent> events,
    CancellationToken cancellationToken = default)
  {
    var deduplicatedEvents = new List<ExportedEvent>();
    var duplicateCount = 0;
    var totalCount = 0;

    foreach (var @event in events)
    {
      if (cancellationToken.IsCancellationRequested)
        break;

      totalCount++;
      var key = CreateEventKey(@event);
      
      if (await IsEventSeenAsync(key, @event.Timestamp, cancellationToken))
      {
        duplicateCount++;
        _logger.LogDebug("Duplicate event detected: {EventId} ({EventType})", 
          @event.EventId, @event.EventType);
      }
      else
      {
        deduplicatedEvents.Add(@event);
        await MarkEventAsSeenAsync(key, @event.Timestamp, cancellationToken);
      }
    }

    _logger.LogInformation("Deduplicated {TotalCount} events, removed {DuplicateCount} duplicates", 
      totalCount, duplicateCount);

    return deduplicatedEvents;
  }

  /// <summary>
  /// Check if an event has been seen within the lookback window
  /// </summary>
  public Task<bool> IsEventSeenAsync(
    string eventKey, 
    DateTimeOffset eventTimestamp, 
    CancellationToken cancellationToken = default)
  {
    // Check memory cache first (fastest)
    var cacheKey = $"event:{eventKey}";
    if (_cache.TryGetValue(cacheKey, out var cachedTimestamp))
    {
      return Task.FromResult(true);
    }

    // Check concurrent dictionary for recent events
    if (_seenEvents.TryGetValue(eventKey, out var seenTimestamp))
    {
      var age = DateTimeOffset.UtcNow - seenTimestamp;
      if (age <= _options.LookbackWindow)
      {
        return Task.FromResult(true);
      }
      else
      {
        // Remove expired entry
        _seenEvents.TryRemove(eventKey, out _);
      }
    }

    return Task.FromResult(false);
  }

  /// <summary>
  /// Mark an event as seen for deduplication tracking
  /// </summary>
  public Task MarkEventAsSeenAsync(
    string eventKey, 
    DateTimeOffset eventTimestamp,
    CancellationToken cancellationToken = default)
  {
    var cacheKey = $"event:{eventKey}";
    var expiration = _options.LookbackWindow;

    // Store in memory cache with size limit
    _cache.Set(cacheKey, eventTimestamp, new MemoryCacheEntryOptions
    {
      AbsoluteExpirationRelativeToNow = expiration,
      Size = 1,
      Priority = CacheItemPriority.Low
    });

    // Also store in concurrent dictionary for faster access
    _seenEvents.TryAdd(eventKey, eventTimestamp);

    _logger.LogTrace("Marked event as seen: {EventKey} at {Timestamp}", eventKey, eventTimestamp);
    return Task.CompletedTask;
  }

  /// <summary>
  /// Remove duplicate events based on various deduplication strategies
  /// </summary>
  public async Task<DeduplicationResult> DeduplicateWithDetailsAsync(
    IEnumerable<ExportedEvent> events,
    DeduplicationStrategy strategy = DeduplicationStrategy.EventIdAndVersion,
    CancellationToken cancellationToken = default)
  {
    var startTime = DateTimeOffset.UtcNow;
    var uniqueEvents = new List<ExportedEvent>();
    var duplicates = new List<DuplicateEventInfo>();
    var seenKeys = new HashSet<string>();

    foreach (var @event in events)
    {
      if (cancellationToken.IsCancellationRequested)
        break;

      var key = strategy switch
      {
        DeduplicationStrategy.EventIdOnly => @event.EventId.ToString(),
        DeduplicationStrategy.EventIdAndVersion => $"{@event.EventId}:{@event.EventVersion}",
        DeduplicationStrategy.SequenceNumber => @event.Sequence.ToString(),
        DeduplicationStrategy.StreamAndVersion => $"{@event.StreamId}:{@event.AggregateVersion}",
        DeduplicationStrategy.ContentHash => await CreateContentHashAsync(@event, cancellationToken),
        _ => CreateEventKey(@event)
      };

      if (seenKeys.Contains(key))
      {
        duplicates.Add(new DuplicateEventInfo
        {
          Event = @event,
          DuplicationKey = key,
          DetectedAt = DateTimeOffset.UtcNow
        });
      }
      else
      {
        seenKeys.Add(key);
        uniqueEvents.Add(@event);
        await MarkEventAsSeenAsync(key, @event.Timestamp, cancellationToken);
      }
    }

    var duration = DateTimeOffset.UtcNow - startTime;
    _logger.LogInformation("Deduplication completed in {Duration}ms: {UniqueCount} unique, {DuplicateCount} duplicates",
      duration.TotalMilliseconds, uniqueEvents.Count, duplicates.Count);

    return new DeduplicationResult
    {
      UniqueEvents = uniqueEvents,
      Duplicates = duplicates,
      ProcessingDuration = duration,
      Strategy = strategy
    };
  }

  /// <summary>
  /// Create a unique key for an event based on ID and version
  /// </summary>
  public string CreateEventKey(ExportedEvent @event)
  {
    return $"{@event.EventId}:{@event.EventVersion}";
  }

  /// <summary>
  /// Create a content-based hash for more sophisticated deduplication
  /// </summary>
  public Task<string> CreateContentHashAsync(ExportedEvent @event, CancellationToken cancellationToken = default)
  {
    var contentToHash = $"{@event.EventType}|{@event.StreamId}|{@event.EventData}|{@event.Timestamp:O}";
    
    using var sha256 = System.Security.Cryptography.SHA256.Create();
    var hashBytes = sha256.ComputeHash(System.Text.Encoding.UTF8.GetBytes(contentToHash));
    return Task.FromResult(Convert.ToHexString(hashBytes));
  }

  /// <summary>
  /// Get current deduplication statistics
  /// </summary>
  public DeduplicationStats GetStats()
  {
    return new DeduplicationStats
    {
      CacheSize = (_cache as MemoryCache)?.Count ?? 0,
      SeenEventsCount = _seenEvents.Count,
      LookbackWindow = _options.LookbackWindow,
      CleanupInterval = _options.CleanupInterval,
      LastCleanupAt = _lastCleanupAt
    };
  }

  private DateTimeOffset _lastCleanupAt = DateTimeOffset.UtcNow;

  private void CleanupExpiredEntries(object? state)
  {
    try
    {
      var cutoffTime = DateTimeOffset.UtcNow - _options.LookbackWindow;
      var keysToRemove = new List<string>();

      foreach (var kvp in _seenEvents)
      {
        if (kvp.Value < cutoffTime)
        {
          keysToRemove.Add(kvp.Key);
        }
      }

      foreach (var key in keysToRemove)
      {
        _seenEvents.TryRemove(key, out _);
      }

      _lastCleanupAt = DateTimeOffset.UtcNow;

      if (keysToRemove.Count > 0)
      {
        _logger.LogDebug("Cleanup removed {ExpiredCount} expired entries", keysToRemove.Count);
      }
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Error during deduplication cleanup");
    }
  }

  public void Dispose()
  {
    if (!_disposed)
    {
      _cleanupTimer?.Dispose();
      (_cache as IDisposable)?.Dispose();
      _seenEvents.Clear();
      _disposed = true;
    }
  }
}

/// <summary>
/// Configuration options for event deduplication
/// </summary>
public class DeduplicationOptions
{
  /// <summary>
  /// How far back to look for duplicate events
  /// </summary>
  public TimeSpan LookbackWindow { get; set; } = TimeSpan.FromHours(24);

  /// <summary>
  /// How often to clean up expired cache entries
  /// </summary>
  public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(15);

  /// <summary>
  /// Maximum number of events to keep in memory cache
  /// </summary>
  public int MaxCacheSize { get; set; } = 100_000;

  /// <summary>
  /// Cache memory limit in bytes
  /// </summary>
  public long? CacheMemoryLimit { get; set; } = 50 * 1024 * 1024; // 50MB
}

/// <summary>
/// Strategies for event deduplication
/// </summary>
public enum DeduplicationStrategy
{
  EventIdOnly,
  EventIdAndVersion,
  SequenceNumber,
  StreamAndVersion,
  ContentHash,
  Custom
}

/// <summary>
/// Result of a deduplication operation
/// </summary>
public class DeduplicationResult
{
  public List<ExportedEvent> UniqueEvents { get; set; } = new();
  public List<DuplicateEventInfo> Duplicates { get; set; } = new();
  public TimeSpan ProcessingDuration { get; set; }
  public DeduplicationStrategy Strategy { get; set; }
}

/// <summary>
/// Information about a duplicate event
/// </summary>
public class DuplicateEventInfo
{
  public ExportedEvent Event { get; set; } = new();
  public string DuplicationKey { get; set; } = string.Empty;
  public DateTimeOffset DetectedAt { get; set; }
}

/// <summary>
/// Statistics about deduplication service
/// </summary>
public class DeduplicationStats
{
  public int CacheSize { get; set; }
  public int SeenEventsCount { get; set; }
  public TimeSpan LookbackWindow { get; set; }
  public TimeSpan CleanupInterval { get; set; }
  public DateTimeOffset LastCleanupAt { get; set; }
}