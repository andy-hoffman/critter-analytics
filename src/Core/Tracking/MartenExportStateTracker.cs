using Marten;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Tracking;

public class MartenExportStateTracker : IExportStateTracker
{
  private readonly IDocumentSession _session;
  private readonly IMemoryCache _cache;
  private readonly ILogger<MartenExportStateTracker> _logger;
  private readonly TimeSpan _cacheExpiry;

  public MartenExportStateTracker(
    IDocumentSession session,
    IMemoryCache cache,
    ILogger<MartenExportStateTracker> logger,
    TimeSpan? cacheExpiry = null)
  {
    _session = session ?? throw new ArgumentNullException(nameof(session));
    _cache = cache ?? throw new ArgumentNullException(nameof(cache));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _cacheExpiry = cacheExpiry ?? TimeSpan.FromMinutes(5);
  }

  public async Task<ExportCheckpoint?> GetLastCheckpoint(string scheduleName, CancellationToken cancellationToken = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(scheduleName);

    var cacheKey = $"checkpoint:{scheduleName}";

    if (_cache.TryGetValue(cacheKey, out ExportCheckpoint? cached))
    {
      _logger.LogDebug("Retrieved cached checkpoint for schedule {ScheduleName}", scheduleName);
      return cached;
    }

    try
    {
      var checkpoint = await _session.Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == scheduleName)
        .OrderByDescending(c => c.Timestamp)
        .FirstOrDefaultAsync(cancellationToken);

      if (checkpoint != null)
      {
        _cache.Set(cacheKey, checkpoint, _cacheExpiry);
        _logger.LogDebug("Retrieved checkpoint for schedule {ScheduleName} at {Timestamp}", 
          scheduleName, checkpoint.Timestamp);
      }
      else
      {
        _logger.LogDebug("No checkpoint found for schedule {ScheduleName}", scheduleName);
      }

      return checkpoint;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to retrieve checkpoint for schedule {ScheduleName}", scheduleName);
      throw;
    }
  }

  public async Task SaveCheckpoint(ExportCheckpoint checkpoint, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(checkpoint);
    ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint.ScheduleName);

    try
    {
      // Set ID if not already set
      if (checkpoint.Id == Guid.Empty)
      {
        checkpoint.Id = Guid.NewGuid();
      }

      // Handle optimistic concurrency by checking for existing checkpoint
      var existing = await _session.Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == checkpoint.ScheduleName)
        .OrderByDescending(c => c.Timestamp)
        .FirstOrDefaultAsync(cancellationToken);

      // Only save if this checkpoint is newer
      if (existing == null || checkpoint.Timestamp >= existing.Timestamp)
      {
        _session.Store(checkpoint);
        await _session.SaveChangesAsync(cancellationToken);

        // Update cache
        var cacheKey = $"checkpoint:{checkpoint.ScheduleName}";
        _cache.Set(cacheKey, checkpoint, _cacheExpiry);

        _logger.LogInformation("Saved checkpoint for schedule {ScheduleName} at {Timestamp}",
          checkpoint.ScheduleName, checkpoint.Timestamp);
      }
      else
      {
        _logger.LogWarning("Attempted to save older checkpoint for schedule {ScheduleName}. " +
          "Existing: {ExistingTimestamp}, New: {NewTimestamp}",
          checkpoint.ScheduleName, existing.Timestamp, checkpoint.Timestamp);
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to save checkpoint for schedule {ScheduleName}", 
        checkpoint.ScheduleName);
      throw;
    }
  }

  public async Task<IReadOnlyList<ExportCheckpoint>> GetHistory(string scheduleName, int count = 10, CancellationToken cancellationToken = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(scheduleName);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

    try
    {
      var history = await _session.Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == scheduleName)
        .OrderByDescending(c => c.Timestamp)
        .Take(count)
        .ToListAsync(cancellationToken);

      _logger.LogDebug("Retrieved {Count} checkpoint history entries for schedule {ScheduleName}",
        history.Count, scheduleName);

      return history;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to retrieve checkpoint history for schedule {ScheduleName}", 
        scheduleName);
      throw;
    }
  }
}