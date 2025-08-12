using Marten;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Marten.Tracking;

/// <summary>
/// Marten-based implementation of export state tracking with caching and optimistic concurrency
/// </summary>
public class MartenExportStateTracker : IExportStateTracker
{
  private readonly IDocumentStore _store;
  private readonly IMemoryCache _cache;
  private readonly ILogger<MartenExportStateTracker> _logger;
  private readonly TimeSpan _cacheExpiration;

  public MartenExportStateTracker(
    IDocumentStore store,
    IMemoryCache cache,
    ILogger<MartenExportStateTracker> logger)
  {
    _store = store ?? throw new ArgumentNullException(nameof(store));
    _cache = cache ?? throw new ArgumentNullException(nameof(cache));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _cacheExpiration = TimeSpan.FromMinutes(5);
  }

  public async Task<ExportCheckpoint?> GetLastCheckpoint(
    string scheduleName,
    CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(scheduleName))
      throw new ArgumentException("Schedule name cannot be null or empty", nameof(scheduleName));

    var cacheKey = $"checkpoint:last:{scheduleName}";

    if (_cache.TryGetValue<ExportCheckpoint>(cacheKey, out var cached))
    {
      _logger.LogDebug("Returning cached checkpoint for schedule {ScheduleName}", scheduleName);
      return cached;
    }

    using var session = _store.QuerySession();
    
    var checkpoint = await session
      .Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == scheduleName)
      .OrderByDescending(c => c.Timestamp)
      .FirstOrDefaultAsync(cancellationToken);

    if (checkpoint != null)
    {
      _cache.Set(cacheKey, checkpoint, _cacheExpiration);
      _logger.LogDebug("Retrieved and cached checkpoint for schedule {ScheduleName} at {Timestamp}", 
        scheduleName, checkpoint.Timestamp);
    }
    else
    {
      _logger.LogDebug("No checkpoint found for schedule {ScheduleName}", scheduleName);
    }

    return checkpoint;
  }

  public async Task SaveCheckpoint(
    ExportCheckpoint checkpoint,
    CancellationToken cancellationToken = default)
  {
    if (checkpoint == null)
      throw new ArgumentNullException(nameof(checkpoint));

    var maxRetries = 3;
    var retryCount = 0;

    while (retryCount < maxRetries)
    {
      try
      {
        using var session = _store.LightweightSession();
        
        // Check for existing checkpoints with the same timestamp (clock skew handling)
        var existing = await session
          .Query<ExportCheckpoint>()
          .Where(c => c.ScheduleName == checkpoint.ScheduleName && 
                     c.Timestamp == checkpoint.Timestamp)
          .FirstOrDefaultAsync(cancellationToken);

        if (existing != null)
        {
          _logger.LogWarning(
            "Checkpoint already exists for schedule {ScheduleName} at {Timestamp}. Skipping duplicate.",
            checkpoint.ScheduleName, checkpoint.Timestamp);
          return;
        }

        // Store the checkpoint
        session.Store(checkpoint);
        await session.SaveChangesAsync(cancellationToken);

        // Invalidate cache
        var cacheKey = $"checkpoint:last:{checkpoint.ScheduleName}";
        _cache.Remove(cacheKey);

        _logger.LogInformation(
          "Saved checkpoint for schedule {ScheduleName} at {Timestamp} with sequence {EventSequence}",
          checkpoint.ScheduleName, checkpoint.Timestamp, checkpoint.EventSequence);

        return;
      }
      catch (Npgsql.PostgresException ex) when (ex.SqlState == "23505") // Unique constraint violation
      {
        retryCount++;
        if (retryCount >= maxRetries)
        {
          _logger.LogError(ex, 
            "Failed to save checkpoint after {Retries} retries due to concurrency conflicts",
            maxRetries);
          throw;
        }

        _logger.LogWarning(ex,
          "Concurrency conflict saving checkpoint, retrying {Retry}/{MaxRetries}",
          retryCount, maxRetries);

        await Task.Delay(TimeSpan.FromMilliseconds(100 * retryCount), cancellationToken);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to save checkpoint for schedule {ScheduleName}", 
          checkpoint.ScheduleName);
        throw;
      }
    }
  }

  public async Task<IReadOnlyList<ExportCheckpoint>> GetHistory(
    string scheduleName,
    int count = 10,
    CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(scheduleName))
      throw new ArgumentException("Schedule name cannot be null or empty", nameof(scheduleName));
    
    if (count <= 0)
      throw new ArgumentOutOfRangeException(nameof(count), "Count must be greater than 0");

    using var session = _store.QuerySession();

    var checkpoints = await session
      .Query<ExportCheckpoint>()
      .Where(c => c.ScheduleName == scheduleName)
      .OrderByDescending(c => c.Timestamp)
      .Take(count)
      .ToListAsync(cancellationToken);

    _logger.LogDebug("Retrieved {Count} checkpoints for schedule {ScheduleName}", 
      checkpoints.Count, scheduleName);

    // Handle out-of-order checkpoints by re-sorting in memory
    var sorted = checkpoints
      .OrderByDescending(c => c.Timestamp)
      .ThenByDescending(c => c.EventSequence)
      .ToList();

    return sorted;
  }
}