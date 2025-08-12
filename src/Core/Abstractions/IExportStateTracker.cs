using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Tracks the state of export operations for resumability and incremental exports
/// </summary>
public interface IExportStateTracker
{
  /// <summary>
  /// Gets the most recent checkpoint for a given schedule
  /// </summary>
  /// <param name="scheduleName">Name of the export schedule</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>The last checkpoint or null if none exists</returns>
  Task<ExportCheckpoint?> GetLastCheckpoint(
    string scheduleName, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Saves a new checkpoint for the given schedule
  /// </summary>
  /// <param name="checkpoint">The checkpoint to save</param>
  /// <param name="cancellationToken">Cancellation token</param>
  Task SaveCheckpoint(
    ExportCheckpoint checkpoint, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets the history of checkpoints for a schedule
  /// </summary>
  /// <param name="scheduleName">Name of the export schedule</param>
  /// <param name="count">Maximum number of checkpoints to return</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>List of checkpoints ordered by timestamp descending</returns>
  Task<IReadOnlyList<ExportCheckpoint>> GetHistory(
    string scheduleName, 
    int count = 10, 
    CancellationToken cancellationToken = default);
}