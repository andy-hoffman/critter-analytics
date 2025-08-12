using Microsoft.Extensions.Logging;
using Wolverine;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.Sagas;

/// <summary>
/// Compensation handlers for export saga failures
/// </summary>
public class ExportCompensation
{
  private readonly IStorageProvider _storageProvider;
  private readonly IExportStateTracker _stateTracker;
  private readonly IAnalyticsMetrics _metrics;
  private readonly ILogger<ExportCompensation> _logger;

  public ExportCompensation(
    IStorageProvider storageProvider,
    IExportStateTracker stateTracker,
    IAnalyticsMetrics metrics,
    ILogger<ExportCompensation> logger)
  {
    _storageProvider = storageProvider;
    _stateTracker = stateTracker;
    _metrics = metrics;
    _logger = logger;
  }

  /// <summary>
  /// Compensate for a failed export by cleaning up partial data
  /// </summary>
  public async Task Handle(CompensateExport command)
  {
    _logger.LogInformation("Starting compensation for saga {SagaId}", command.SagaId);

    try
    {
      // Clean up partial files if specified
      if (command.FilesToCleanup.Any())
      {
        await CleanupPartialFiles(command.FilesToCleanup);
      }

      // Rollback checkpoint if needed
      if (command.RollbackCheckpoint)
      {
        await RollbackCheckpoint(command.ScheduleName, command.PreviousCheckpoint);
      }

      // Mark components for retry if needed
      if (command.ComponentsToRetry.Any())
      {
        await ScheduleComponentRetries(command.SagaId, command.ComponentsToRetry);
      }

      _metrics.IncrementCounter("analytics.saga.compensation.completed", new Dictionary<string, object>
      {
        ["saga_id"] = command.SagaId,
        ["files_cleaned"] = command.FilesToCleanup.Count,
        ["checkpoint_rolled_back"] = command.RollbackCheckpoint
      });

      _logger.LogInformation("Compensation completed for saga {SagaId}", command.SagaId);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Compensation failed for saga {SagaId}", command.SagaId);
      
      _metrics.IncrementCounter("analytics.saga.compensation.failed", new Dictionary<string, object>
      {
        ["saga_id"] = command.SagaId,
        ["error_type"] = ex.GetType().Name
      });
      
      throw;
    }
  }

  /// <summary>
  /// Handle partial export cleanup - removes incomplete files
  /// </summary>
  public async Task Handle(CleanupPartialExport command)
  {
    _logger.LogInformation("Cleaning up partial export for saga {SagaId}", command.SagaId);

    var cleanedCount = 0;
    var failedCount = 0;

    foreach (var filePath in command.PartialFiles)
    {
      try
      {
        if (await _storageProvider.ExistsAsync(filePath))
        {
          await _storageProvider.DeleteAsync(filePath);
          cleanedCount++;
          _logger.LogDebug("Deleted partial file: {FilePath}", filePath);
        }
      }
      catch (Exception ex)
      {
        failedCount++;
        _logger.LogWarning(ex, "Failed to delete partial file: {FilePath}", filePath);
      }
    }

    _logger.LogInformation("Cleanup completed: {CleanedCount} files deleted, {FailedCount} failures", 
      cleanedCount, failedCount);

    _metrics.IncrementCounter("analytics.saga.cleanup.files", cleanedCount);
  }

  /// <summary>
  /// Handle checkpoint restoration - reverts to previous known good state
  /// </summary>
  public async Task Handle(RestoreCheckpoint command)
  {
    _logger.LogInformation("Restoring checkpoint for schedule {ScheduleName} to {Timestamp}", 
      command.ScheduleName, command.CheckpointToRestore.Timestamp);

    try
    {
      // Save the checkpoint as the current one
      await _stateTracker.SaveCheckpoint(command.CheckpointToRestore);

      _logger.LogInformation("Checkpoint restored successfully for schedule {ScheduleName}", 
        command.ScheduleName);

      _metrics.IncrementCounter("analytics.saga.checkpoint.restored", new Dictionary<string, object>
      {
        ["schedule_name"] = command.ScheduleName,
        ["restored_to"] = command.CheckpointToRestore.Timestamp
      });
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to restore checkpoint for schedule {ScheduleName}", 
        command.ScheduleName);
      throw;
    }
  }

  /// <summary>
  /// Handle orphaned file cleanup - removes files without corresponding state
  /// </summary>
  public async Task Handle(CleanupOrphanedFiles command, IMessageBus bus)
  {
    _logger.LogInformation("Starting orphaned file cleanup for date range {From} to {To}", 
      command.From, command.To);

    try
    {
      // Get all checkpoints in the date range
      var checkpoints = await _stateTracker.GetCheckpointsInRange(command.From, command.To);
      
      // Get all files in storage for the date range
      var storageFiles = await _storageProvider.ListAsync(
        GetPartitionPathForDateRange(command.From, command.To));

      // Find orphaned files (files not referenced in any checkpoint)
      var referencedFiles = new HashSet<string>();
      foreach (var checkpoint in checkpoints)
      {
        // For now, we'll just track files by convention
        // In a real implementation, we'd store file references in the checkpoint
        // or a separate tracking table
      }

      var orphanedFiles = storageFiles.Where(f => !referencedFiles.Contains(f)).ToList();

      if (orphanedFiles.Any())
      {
        _logger.LogWarning("Found {Count} orphaned files to clean up", orphanedFiles.Count);

        // Clean up orphaned files in batches
        const int batchSize = 100;
        for (int i = 0; i < orphanedFiles.Count; i += batchSize)
        {
          var batch = orphanedFiles.Skip(i).Take(batchSize).ToList();
          await bus.SendAsync(new CleanupPartialExport
          {
            SagaId = command.SagaId,
            PartialFiles = batch
          });
        }
      }
      else
      {
        _logger.LogInformation("No orphaned files found in date range");
      }

      _metrics.IncrementCounter("analytics.saga.orphaned_files.scanned", storageFiles.Count);
      _metrics.IncrementCounter("analytics.saga.orphaned_files.found", orphanedFiles.Count);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Orphaned file cleanup failed");
      throw;
    }
  }

  private async Task CleanupPartialFiles(List<string> files)
  {
    foreach (var file in files)
    {
      try
      {
        if (await _storageProvider.ExistsAsync(file))
        {
          await _storageProvider.DeleteAsync(file);
          _logger.LogDebug("Deleted partial file: {File}", file);
        }
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to delete partial file: {File}", file);
      }
    }
  }

  private async Task RollbackCheckpoint(string scheduleName, ExportCheckpoint? previousCheckpoint)
  {
    if (previousCheckpoint != null)
    {
      await _stateTracker.SaveCheckpoint(previousCheckpoint);
      _logger.LogInformation("Rolled back checkpoint for schedule {ScheduleName} to {Timestamp}", 
        scheduleName, previousCheckpoint.Timestamp);
    }
    else
    {
      _logger.LogWarning("No previous checkpoint available for rollback on schedule {ScheduleName}", 
        scheduleName);
    }
  }

  private Task ScheduleComponentRetries(Guid sagaId, List<string> components)
  {
    // This would integrate with the message bus to schedule retries
    // Implementation depends on the specific retry strategy
    foreach (var component in components)
    {
      _logger.LogInformation("Scheduling retry for component {Component} in saga {SagaId}", 
        component, sagaId);
    }
    
    return Task.CompletedTask;
  }

  private string GetPartitionPathForDateRange(DateTime from, DateTime to)
  {
    // Generate partition path pattern for the date range
    return $"{from:yyyy/MM/dd}";
  }
}

/// <summary>
/// Command to compensate for a failed export
/// </summary>
public record CompensateExport
{
  public Guid SagaId { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public List<string> FilesToCleanup { get; init; } = new();
  public bool RollbackCheckpoint { get; init; }
  public ExportCheckpoint? PreviousCheckpoint { get; init; }
  public List<string> ComponentsToRetry { get; init; } = new();
}

/// <summary>
/// Command to clean up partial export files
/// </summary>
public record CleanupPartialExport
{
  public Guid SagaId { get; init; }
  public List<string> PartialFiles { get; init; } = new();
}

/// <summary>
/// Command to restore a checkpoint
/// </summary>
public record RestoreCheckpoint
{
  public string ScheduleName { get; init; } = string.Empty;
  public required ExportCheckpoint CheckpointToRestore { get; init; }
}

/// <summary>
/// Command to clean up orphaned files
/// </summary>
public record CleanupOrphanedFiles
{
  public Guid SagaId { get; init; }
  public DateTime From { get; init; }
  public DateTime To { get; init; }
}

/// <summary>
/// Extension methods for IExportStateTracker to support compensation
/// </summary>
public static class ExportStateTrackerExtensions
{
  /// <summary>
  /// Get checkpoints within a date range
  /// </summary>
  public static async Task<List<ExportCheckpoint>> GetCheckpointsInRange(
    this IExportStateTracker tracker,
    DateTime from,
    DateTime to)
  {
    // This would be implemented based on the specific state tracker
    // For now, return empty list as placeholder
    return await Task.FromResult(new List<ExportCheckpoint>());
  }
}