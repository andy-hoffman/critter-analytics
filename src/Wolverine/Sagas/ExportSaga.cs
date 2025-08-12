using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Attributes;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.Sagas;

/// <summary>
/// Saga for orchestrating export operations with state management and compensation
/// </summary>
public class ExportSaga : Saga
{
  public Guid Id { get; set; }
  public string ScheduleName { get; set; } = string.Empty;
  public ExportType Type { get; set; }
  public DateTime StartedAt { get; set; }
  public DateTime? CompletedAt { get; set; }
  public ExportState State { get; set; }
  public List<ComponentExportResult> Results { get; set; } = new();
  public List<string> PendingComponents { get; set; } = new();
  public List<string> FailedComponents { get; set; } = new();
  public Dictionary<string, ComponentStatus> ComponentStatuses { get; set; } = new();
  public string? FailureReason { get; set; }
  public List<string> ExportedFiles { get; set; } = new();
  public DateTime? CompensatedAt { get; set; }
  public int RetryCount { get; set; }
  public DateTime From { get; set; }
  public DateTime To { get; set; }
  public long FromSequence { get; set; }
  public long ToSequence { get; set; }
  public Dictionary<string, object> Metadata { get; set; } = new();

  /// <summary>
  /// Start a new export saga
  /// </summary>
  public static (ExportSaga, ExportStarted) Start(StartExport command, ILogger<ExportSaga> logger)
  {
    logger.LogInformation("Starting export saga for schedule {ScheduleName}", command.ScheduleName);
    
    var saga = new ExportSaga
    {
      Id = command.SagaId ?? Guid.NewGuid(),
      ScheduleName = command.ScheduleName,
      Type = command.Type,
      StartedAt = DateTime.UtcNow,
      State = ExportState.Started,
      From = command.From,
      To = command.To,
      FromSequence = command.FromSequence,
      ToSequence = command.ToSequence,
      Metadata = command.Metadata ?? new Dictionary<string, object>()
    };

    // Determine which components to export based on configuration
    if (command.IncludeEventStreams)
      saga.PendingComponents.Add("EventStreams");
    if (command.IncludeAggregates)
      saga.PendingComponents.Add("Aggregates");
    if (command.IncludeTimeSeries)
      saga.PendingComponents.Add("TimeSeries");

    var started = new ExportStarted
    {
      SagaId = saga.Id,
      ScheduleName = saga.ScheduleName,
      Type = saga.Type,
      StartedAt = saga.StartedAt,
      ComponentCount = saga.PendingComponents.Count
    };

    return (saga, started);
  }

  /// <summary>
  /// Handle component export completion
  /// </summary>
  public void Handle(ComponentExportCompleted @event, ILogger<ExportSaga> logger)
  {
    logger.LogInformation("Component {ComponentType} completed for saga {SagaId}", 
      @event.ComponentType, Id);

    Results.Add(@event.Result);
    PendingComponents.Remove(@event.ComponentType);
    
    // Update component status
    ComponentStatuses[@event.ComponentType] = @event.Result.Success 
      ? ComponentStatus.Completed 
      : ComponentStatus.Failed;

    if (!@event.Result.Success)
    {
      FailedComponents.Add(@event.ComponentType);
    }

    // Check if all components are complete
    if (PendingComponents.Count == 0)
    {
      CompleteExport(logger);
    }
  }

  /// <summary>
  /// Handle component export failure
  /// </summary>
  public ExportComponentRetry? Handle(ComponentExportFailed @event, ILogger<ExportSaga> logger)
  {
    logger.LogError("Component {ComponentType} failed for saga {SagaId}: {Error}", 
      @event.ComponentType, Id, @event.Error);

    // Increment retry count for the failure
    RetryCount = @event.RetryCount;
    
    // Add failed result
    var failedResult = ComponentExportResult.CreateFailure(
      @event.ComponentType,
      @event.Duration,
      @event.Error,
      @event.Exception);
    
    Results.Add(failedResult);
    PendingComponents.Remove(@event.ComponentType);
    FailedComponents.Add(@event.ComponentType);

    // Determine if we should retry
    if (@event.RetryCount < 3)
    {
      logger.LogInformation("Scheduling retry {RetryCount} for component {ComponentType}", 
        @event.RetryCount + 1, @event.ComponentType);

      return new ExportComponentRetry
      {
        SagaId = Id,
        ComponentType = @event.ComponentType,
        RetryCount = @event.RetryCount + 1,
        ScheduleDelay = TimeSpan.FromSeconds(Math.Pow(2, @event.RetryCount + 1))
      };
    }

    // Check if all components are complete (including failures)
    if (PendingComponents.Count == 0)
    {
      CompleteExport(logger);
    }

    return null;
  }

  /// <summary>
  /// Handle export timeout
  /// </summary>
  public void Handle(ExportTimedOut @event, ILogger<ExportSaga> logger)
  {
    logger.LogWarning("Export saga {SagaId} timed out after {Duration}", 
      Id, DateTime.UtcNow - StartedAt);

    State = ExportState.TimedOut;
    CompletedAt = DateTime.UtcNow;
    
    // Trigger compensation for any pending components
    foreach (var component in PendingComponents)
    {
      FailedComponents.Add(component);
    }
    
    PendingComponents.Clear();
    
    // Mark saga as completed
    MarkCompleted();
  }

  /// <summary>
  /// Handle export cancellation
  /// </summary>
  public void Handle(CancelExport command, ILogger<ExportSaga> logger)
  {
    logger.LogInformation("Cancelling export saga {SagaId}", Id);

    State = ExportState.Cancelled;
    CompletedAt = DateTime.UtcNow;
    
    // Mark saga as completed
    MarkCompleted();
  }

  /// <summary>
  /// Complete the export and mark saga as done
  /// </summary>
  private void CompleteExport(ILogger<ExportSaga> logger)
  {
    CompletedAt = DateTime.UtcNow;
    
    if (FailedComponents.Count == 0)
    {
      State = ExportState.Completed;
      logger.LogInformation("Export saga {SagaId} completed successfully", Id);
    }
    else if (FailedComponents.Count == Results.Count)
    {
      State = ExportState.Failed;
      logger.LogError("Export saga {SagaId} failed completely", Id);
    }
    else
    {
      State = ExportState.PartiallyCompleted;
      logger.LogWarning("Export saga {SagaId} partially completed with {FailedCount} failures", 
        Id, FailedComponents.Count);
    }

    // Mark saga as completed
    MarkCompleted();
  }

  /// <summary>
  /// Check if all components are complete
  /// </summary>
  public bool AllComponentsComplete() => PendingComponents.Count == 0;

  /// <summary>
  /// Get export duration
  /// </summary>
  public TimeSpan GetDuration() => (CompletedAt ?? DateTime.UtcNow) - StartedAt;

  /// <summary>
  /// Get total record count from all completed components
  /// </summary>
  public long GetTotalRecordCount() => Results.Sum(r => r.RecordCount);

  /// <summary>
  /// Get success rate as a percentage
  /// </summary>
  public double GetSuccessRate()
  {
    if (Results.Count == 0) return 0;
    var successCount = Results.Count(r => r.Success);
    return (double)successCount / Results.Count * 100;
  }
}

/// <summary>
/// Export state enumeration
/// </summary>
public enum ExportState
{
  Started,
  Running,
  Completed,
  PartiallyCompleted,
  Failed,
  Cancelled,
  TimedOut
}

/// <summary>
/// Command to start an export
/// </summary>
public record StartExport
{
  public Guid? SagaId { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public ExportType Type { get; init; }
  public DateTime From { get; init; }
  public DateTime To { get; init; }
  public long FromSequence { get; init; }
  public long ToSequence { get; init; }
  public bool IncludeEventStreams { get; init; } = true;
  public bool IncludeAggregates { get; init; } = true;
  public bool IncludeTimeSeries { get; init; } = true;
  public Dictionary<string, object>? Metadata { get; init; }
}

/// <summary>
/// Event published when export starts
/// </summary>
public record ExportStarted
{
  public Guid SagaId { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public ExportType Type { get; init; }
  public DateTime StartedAt { get; init; }
  public int ComponentCount { get; init; }
}

/// <summary>
/// Event published when a component export completes
/// </summary>
public record ComponentExportCompleted
{
  public Guid SagaId { get; init; }
  public string ComponentType { get; init; } = string.Empty;
  public required ComponentExportResult Result { get; init; }
}

/// <summary>
/// Event published when a component export fails
/// </summary>
public record ComponentExportFailed
{
  public Guid SagaId { get; init; }
  public string ComponentType { get; init; } = string.Empty;
  public string Error { get; init; } = string.Empty;
  public Exception? Exception { get; init; }
  public TimeSpan Duration { get; init; }
  public int RetryCount { get; init; }
}

/// <summary>
/// Command to retry a component export
/// </summary>
public record ExportComponentRetry
{
  public Guid SagaId { get; init; }
  public string ComponentType { get; init; } = string.Empty;
  public int RetryCount { get; init; }
  public TimeSpan ScheduleDelay { get; init; }
}

/// <summary>
/// Event published when export times out
/// </summary>
public record ExportTimedOut
{
  public Guid SagaId { get; init; }
  public DateTime TimedOutAt { get; init; }
}

/// <summary>
/// Command to cancel an export
/// </summary>
public record CancelExport
{
  public Guid SagaId { get; init; }
  public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// Event published when export completes (success or failure)
/// </summary>
public record ExportCompleted
{
  public Guid SagaId { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public ExportState FinalState { get; init; }
  public DateTime CompletedAt { get; init; }
  public TimeSpan Duration { get; init; }
  public long TotalRecordCount { get; init; }
  public double SuccessRate { get; init; }
  public List<string> FailedComponents { get; init; } = new();
}

/// <summary>
/// Component status enumeration
/// </summary>
public enum ComponentStatus
{
  Pending,
  Running,
  Completed,
  Failed,
  Skipped
}

/// <summary>
/// Additional saga messages
/// </summary>
public record LoadSagaQuery(Guid SagaId);
public record ExportEventStreams
{
  public Guid SagaId { get; init; }
  public DateTimeOffset From { get; init; }
  public DateTimeOffset To { get; init; }
  public long FromSequence { get; init; }
  public int RetryCount { get; init; }
}

public record ExportAggregates
{
  public Guid SagaId { get; init; }
  public DateTime From { get; init; }
  public DateTime To { get; init; }
  public int RetryCount { get; init; }
}

public record ExportTimeSeries
{
  public Guid SagaId { get; init; }
  public DateTime From { get; init; }
  public DateTime To { get; init; }
  public int RetryCount { get; init; }
}

public record ExportTimeout
{
  public Guid ExportId { get; init; }
  public DateTime TimedOutAt { get; init; }
}

public record ExportFailed
{
  public Guid ExportId { get; init; }
  public string Reason { get; init; } = string.Empty;
}

public record StartCompensation
{
  public Guid ExportId { get; init; }
  public string Reason { get; init; } = string.Empty;
}

public record CompensationStarted
{
  public Guid ExportId { get; init; }
}

public record CompensationCompleted
{
  public Guid ExportId { get; init; }
}

public record FileCleanupCompleted
{
  public Guid ExportId { get; init; }
}

public record ComponentExportStarted
{
  public Guid SagaId { get; init; }
  public string ComponentName { get; init; } = string.Empty;
}