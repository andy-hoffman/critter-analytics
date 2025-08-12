using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Mocks;

/// <summary>
/// Mock implementation of IExportStateTracker for testing
/// </summary>
public class MockExportStateTracker : IExportStateTracker
{
  private readonly Dictionary<string, List<ExportCheckpoint>> _checkpoints = new();

  public Task<ExportCheckpoint?> GetLastCheckpoint(string scheduleName, CancellationToken cancellationToken = default)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints) && checkpoints.Any())
    {
      return Task.FromResult<ExportCheckpoint?>(checkpoints.OrderByDescending(c => c.Timestamp).First());
    }
    return Task.FromResult<ExportCheckpoint?>(null);
  }

  public Task SaveCheckpoint(ExportCheckpoint checkpoint, CancellationToken cancellationToken = default)
  {
    if (!_checkpoints.ContainsKey(checkpoint.ScheduleName))
    {
      _checkpoints[checkpoint.ScheduleName] = new List<ExportCheckpoint>();
    }
    
    _checkpoints[checkpoint.ScheduleName].Add(checkpoint);
    return Task.CompletedTask;
  }

  public Task<IReadOnlyList<ExportCheckpoint>> GetHistory(
    string scheduleName, 
    int count = 10, 
    CancellationToken cancellationToken = default)
  {
    if (_checkpoints.TryGetValue(scheduleName, out var checkpoints))
    {
      var history = checkpoints
        .OrderByDescending(c => c.Timestamp)
        .Take(count)
        .ToList()
        .AsReadOnly();
      return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(history);
    }
    
    return Task.FromResult<IReadOnlyList<ExportCheckpoint>>(new List<ExportCheckpoint>().AsReadOnly());
  }

  // Helper methods for testing
  public void ClearAll() => _checkpoints.Clear();
  public int GetCheckpointCount(string scheduleName) => 
    _checkpoints.TryGetValue(scheduleName, out var checkpoints) ? checkpoints.Count : 0;
}