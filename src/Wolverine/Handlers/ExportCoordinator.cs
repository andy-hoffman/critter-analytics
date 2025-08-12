using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wolverine;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Messages;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Coordinates multiple export types and manages dependencies between exports using saga pattern
/// </summary>
public class ExportCoordinator
{
  private readonly IEventStreamExporter _eventStreamExporter;
  private readonly IAggregateExporter _aggregateExporter;
  private readonly ITimeSeriesExporter _timeSeriesExporter;
  private readonly IMessageBus _messageBus;
  private readonly ILogger<ExportCoordinator> _logger;
  private readonly LegacyExportSagaStateManager _sagaStateManager;
  private readonly AnalyticsOptions _options;

  public ExportCoordinator(
    IEventStreamExporter eventStreamExporter,
    IAggregateExporter aggregateExporter,
    ITimeSeriesExporter timeSeriesExporter,
    IMessageBus messageBus,
    ILogger<ExportCoordinator> logger,
    LegacyExportSagaStateManager sagaStateManager,
    IOptions<AnalyticsOptions> options)
  {
    _eventStreamExporter = eventStreamExporter;
    _aggregateExporter = aggregateExporter;
    _timeSeriesExporter = timeSeriesExporter;
    _messageBus = messageBus;
    _logger = logger;
    _sagaStateManager = sagaStateManager;
    _options = options.Value;
  }

  /// <summary>
  /// Coordinate a complex export operation with multiple data types and dependencies
  /// </summary>
  public async Task<ExportCoordinationResult> CoordinateExport(
    string correlationId,
    string scheduleName,
    ExportCoordinationPlan plan,
    CancellationToken cancellationToken = default)
  {
    var sagaId = $"export-saga-{correlationId}";
    using var activity = new Activity("ExportCoordination").Start();
    activity?.SetTag("export.correlation", correlationId);
    activity?.SetTag("export.saga", sagaId);

    _logger.LogInformation("Starting export coordination for {ScheduleName} with saga {SagaId} - Plan: {PlanSteps} steps",
      scheduleName, sagaId, plan.Steps.Count);

    var saga = await _sagaStateManager.CreateSaga(sagaId, correlationId, scheduleName, plan);
    var result = new ExportCoordinationResult
    {
      CorrelationId = correlationId,
      SagaId = sagaId,
      ScheduleName = scheduleName,
      StartTime = DateTimeOffset.UtcNow,
      StepResults = new List<ExportStepResult>()
    };

    try
    {
      await ExecuteSagaSteps(saga, result, cancellationToken);

      result.Success = result.StepResults.All(r => r.Success);
      result.EndTime = DateTimeOffset.UtcNow;

      if (result.Success)
      {
        await _sagaStateManager.CompleteSaga(sagaId);
        _logger.LogInformation("Export coordination completed successfully for {ScheduleName} - {StepsCompleted}/{TotalSteps} steps",
          scheduleName, result.StepResults.Count(r => r.Success), result.StepResults.Count);
      }
      else
      {
        await _sagaStateManager.FailSaga(sagaId, "One or more export steps failed");
        _logger.LogWarning("Export coordination completed with failures for {ScheduleName} - {StepsFailed}/{TotalSteps} steps failed",
          scheduleName, result.StepResults.Count(r => !r.Success), result.StepResults.Count);
      }

      return result;
    }
    catch (Exception ex)
    {
      result.Success = false;
      result.EndTime = DateTimeOffset.UtcNow;
      result.Error = ex;

      await _sagaStateManager.FailSaga(sagaId, ex.Message);
      
      _logger.LogError(ex, "Export coordination failed for {ScheduleName} with saga {SagaId}",
        scheduleName, sagaId);

      throw;
    }
  }

  private async Task ExecuteSagaSteps(
    LegacyExportSaga saga,
    ExportCoordinationResult result,
    CancellationToken cancellationToken)
  {
    foreach (var step in saga.Plan.Steps)
    {
      if (cancellationToken.IsCancellationRequested)
        break;

      _logger.LogInformation("Executing export step {StepName} for saga {SagaId}", step.Name, saga.SagaId);

      var stepResult = await ExecuteStep(saga, step, cancellationToken);
      result.StepResults.Add(stepResult);

      await _sagaStateManager.UpdateSagaProgress(saga.SagaId, step.Name, stepResult);

      if (!stepResult.Success)
      {
        if (step.IsCritical)
        {
          _logger.LogError("Critical step {StepName} failed for saga {SagaId}, aborting coordination",
            step.Name, saga.SagaId);
          break;
        }
        else
        {
          _logger.LogWarning("Non-critical step {StepName} failed for saga {SagaId}, continuing with remaining steps",
            step.Name, saga.SagaId);
        }
      }

      // Check dependencies for remaining steps
      if (stepResult.Success && step.EnablesDependentSteps.Any())
      {
        await EnableDependentSteps(saga, step.EnablesDependentSteps);
      }
    }
  }

  private async Task<ExportStepResult> ExecuteStep(
    LegacyExportSaga saga,
    ExportCoordinationStep step,
    CancellationToken cancellationToken)
  {
    var stepStopwatch = Stopwatch.StartNew();
    var stepResult = new ExportStepResult
    {
      StepName = step.Name,
      StartTime = DateTimeOffset.UtcNow
    };

    try
    {
      ComponentExportResult componentResult = step.DataType switch
      {
        ExportDataType.EventStreams => await ExecuteEventStreamStep(step, cancellationToken),
        ExportDataType.Aggregates => await ExecuteAggregateStep(step, cancellationToken),
        ExportDataType.TimeSeries => await ExecuteTimeSeriesStep(step, cancellationToken),
        _ => throw new ArgumentException($"Unknown data type: {step.DataType}")
      };

      stepResult.Success = componentResult.Success;
      stepResult.ComponentResult = componentResult;
      stepResult.RecordsProcessed = componentResult.RecordCount;

      if (componentResult.Success)
      {
        _logger.LogInformation("Step {StepName} completed successfully: {RecordCount} records in {Duration}ms",
          step.Name, componentResult.RecordCount, componentResult.Duration.TotalMilliseconds);
      }
      else
      {
        _logger.LogError("Step {StepName} failed: {ErrorMessage}",
          step.Name, componentResult.ErrorMessage);
        stepResult.ErrorMessage = componentResult.ErrorMessage;
      }
    }
    catch (Exception ex)
    {
      stepResult.Success = false;
      stepResult.ErrorMessage = ex.Message;
      stepResult.Exception = ex;

      _logger.LogError(ex, "Step {StepName} threw exception", step.Name);
    }
    finally
    {
      stepStopwatch.Stop();
      stepResult.EndTime = DateTimeOffset.UtcNow;
      stepResult.Duration = stepStopwatch.Elapsed;
    }

    return stepResult;
  }

  private async Task<ComponentExportResult> ExecuteEventStreamStep(
    ExportCoordinationStep step, 
    CancellationToken cancellationToken)
  {
    return step.ExportType == ExportType.Full
      ? await _eventStreamExporter.ExportFull(step.FromTimestamp, step.ToTimestamp, cancellationToken)
      : await _eventStreamExporter.ExportIncremental(step.FromTimestamp, step.ToTimestamp, step.FromSequence, cancellationToken);
  }

  private async Task<ComponentExportResult> ExecuteAggregateStep(
    ExportCoordinationStep step,
    CancellationToken cancellationToken)
  {
    _logger.LogDebug("Executing aggregate export step from {From} to {To}", 
      step.FromTimestamp, step.ToTimestamp);

    try
    {
      // Use ExportMultipleSnapshots for full export, or ExportMultipleChanged for incremental
      if (step.ExportType == ExportType.Full)
      {
        // For full exports, get snapshots of all configured aggregate types
        var aggregateTypes = _options.AggregateTypes ?? new List<Type>();
        if (!aggregateTypes.Any())
        {
          _logger.LogWarning("No aggregate types configured for full export");
          return ComponentExportResult.CreateSuccess("Aggregates", 0, TimeSpan.Zero);
        }
        
        var results = await _aggregateExporter.ExportMultipleSnapshots(aggregateTypes, cancellationToken);
        
        // Aggregate results
        var totalRecords = results.Sum(r => r.RecordCount);
        var success = results.All(r => r.Success);
        var totalDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
        
        return new ComponentExportResult
        {
          Type = "Aggregates",
          Success = success,
          RecordCount = totalRecords,
          Duration = totalDuration,
          Metadata = new Dictionary<string, object>
          {
            ["AggregateTypeCount"] = results.Count,
            ["SuccessfulExports"] = results.Count(r => r.Success)
          }
        };
      }
      else
      {
        // For incremental exports, get changed aggregates within time range
        var aggregateTypes = _options.AggregateTypes ?? new List<Type>();
        if (!aggregateTypes.Any())
        {
          _logger.LogWarning("No aggregate types configured for incremental export");
          return ComponentExportResult.CreateSuccess("Aggregates", 0, TimeSpan.Zero);
        }
        
        var results = await _aggregateExporter.ExportMultipleChanged(
          aggregateTypes, step.FromTimestamp, step.ToTimestamp, cancellationToken);
        
        // Aggregate results
        var totalRecords = results.Sum(r => r.RecordCount);
        var success = results.All(r => r.Success);
        var totalDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
        
        return new ComponentExportResult
        {
          Type = "Aggregates",
          Success = success,
          RecordCount = totalRecords,
          Duration = totalDuration,
          Metadata = new Dictionary<string, object>
          {
            ["AggregateTypeCount"] = results.Count,
            ["SuccessfulExports"] = results.Count(r => r.Success)
          }
        };
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to execute aggregate export step");
      return ComponentExportResult.CreateFailure("Aggregates", TimeSpan.Zero, ex.Message, ex);
    }
  }

  private async Task<ComponentExportResult> ExecuteTimeSeriesStep(
    ExportCoordinationStep step,
    CancellationToken cancellationToken)
  {
    _logger.LogDebug("Executing time series export step from {From} to {To}", 
      step.FromTimestamp, step.ToTimestamp);

    try
    {
      // Use ExportLatestMetrics for full export, or ExportMetrics for time-ranged export
      if (step.ExportType == ExportType.Full)
      {
        // For full exports, get all available time series metrics
        var results = await _timeSeriesExporter.ExportLatestMetrics(cancellationToken);
        
        // Aggregate the results
        var totalRecords = results.Sum(r => r.RecordCount);
        var success = results.All(r => r.Success);
        var totalDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
        
        return new ComponentExportResult
        {
          Type = "TimeSeries",
          Success = success,
          RecordCount = totalRecords,
          Duration = totalDuration,
          Metadata = new Dictionary<string, object>
          {
            ["TimeSeriesTypeCount"] = results.Count,
            ["SuccessfulExports"] = results.Count(r => r.Success)
          }
        };
      }
      else
      {
        // For incremental exports, get time series metrics within the time range
        var from = step.FromTimestamp;
        var to = step.ToTimestamp;
        
        // Get configured time series types or use an empty list
        var metricsTypes = _options.TimeSeriesProjections ?? new List<Type>();
        if (!metricsTypes.Any())
        {
          _logger.LogWarning("No time series projections configured for incremental export");
          return ComponentExportResult.CreateSuccess("TimeSeries", 0, TimeSpan.Zero);
        }
        
        var results = await _timeSeriesExporter.ExportMultipleMetrics(metricsTypes, from, to, cancellationToken);
        
        // Aggregate the results
        var totalRecords = results.Sum(r => r.RecordCount);
        var success = results.All(r => r.Success);
        var totalDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
        
        return new ComponentExportResult
        {
          Type = "TimeSeries", 
          Success = success,
          RecordCount = totalRecords,
          Duration = totalDuration,
          Metadata = new Dictionary<string, object>
          {
            ["TimeSeriesTypeCount"] = results.Count,
            ["SuccessfulExports"] = results.Count(r => r.Success)
          }
        };
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to execute time series export step");
      return ComponentExportResult.CreateFailure("TimeSeries", TimeSpan.Zero, ex.Message, ex);
    }
  }

  private async Task EnableDependentSteps(LegacyExportSaga saga, List<string> dependentStepNames)
  {
    foreach (var stepName in dependentStepNames)
    {
      var dependentStep = saga.Plan.Steps.FirstOrDefault(s => s.Name == stepName);
      if (dependentStep != null)
      {
        dependentStep.IsEnabled = true;
        _logger.LogDebug("Enabled dependent step {StepName} for saga {SagaId}", stepName, saga.SagaId);
      }
    }

    await _sagaStateManager.UpdateSagaDependencies(saga.SagaId, dependentStepNames);
  }
}

/// <summary>
/// Manages the state of export coordination sagas
/// </summary>
public class LegacyExportSagaStateManager
{
  private readonly ILogger<LegacyExportSagaStateManager> _logger;
  private readonly Dictionary<string, LegacyExportSaga> _activeSagas = new();
  private readonly object _lock = new object();

  public LegacyExportSagaStateManager(ILogger<LegacyExportSagaStateManager> logger)
  {
    _logger = logger;
  }

  public async Task<LegacyExportSaga> CreateSaga(
    string sagaId,
    string correlationId, 
    string scheduleName,
    ExportCoordinationPlan plan)
  {
    var saga = new LegacyExportSaga
    {
      SagaId = sagaId,
      CorrelationId = correlationId,
      ScheduleName = scheduleName,
      Plan = plan,
      State = SagaState.Running,
      StartTime = DateTimeOffset.UtcNow,
      StepProgress = new Dictionary<string, ExportStepResult>()
    };

    lock (_lock)
    {
      _activeSagas[sagaId] = saga;
    }

    _logger.LogInformation("Created export saga {SagaId} for schedule {ScheduleName} with {StepCount} steps",
      sagaId, scheduleName, plan.Steps.Count);

    return await Task.FromResult(saga);
  }

  public async Task UpdateSagaProgress(string sagaId, string stepName, ExportStepResult stepResult)
  {
    lock (_lock)
    {
      if (_activeSagas.TryGetValue(sagaId, out var saga))
      {
        saga.StepProgress[stepName] = stepResult;
        saga.LastUpdated = DateTimeOffset.UtcNow;
      }
    }

    await Task.CompletedTask;
  }

  public async Task UpdateSagaDependencies(string sagaId, List<string> enabledSteps)
  {
    lock (_lock)
    {
      if (_activeSagas.TryGetValue(sagaId, out var saga))
      {
        foreach (var stepName in enabledSteps)
        {
          var step = saga.Plan.Steps.FirstOrDefault(s => s.Name == stepName);
          if (step != null)
          {
            step.IsEnabled = true;
          }
        }
        saga.LastUpdated = DateTimeOffset.UtcNow;
      }
    }

    await Task.CompletedTask;
  }

  public async Task CompleteSaga(string sagaId)
  {
    lock (_lock)
    {
      if (_activeSagas.TryGetValue(sagaId, out var saga))
      {
        saga.State = SagaState.Completed;
        saga.EndTime = DateTimeOffset.UtcNow;
        saga.LastUpdated = DateTimeOffset.UtcNow;
        
        // Could move to completed sagas collection for history
        _activeSagas.Remove(sagaId);
      }
    }

    _logger.LogInformation("Completed export saga {SagaId}", sagaId);
    await Task.CompletedTask;
  }

  public async Task FailSaga(string sagaId, string errorMessage)
  {
    lock (_lock)
    {
      if (_activeSagas.TryGetValue(sagaId, out var saga))
      {
        saga.State = SagaState.Failed;
        saga.ErrorMessage = errorMessage;
        saga.EndTime = DateTimeOffset.UtcNow;
        saga.LastUpdated = DateTimeOffset.UtcNow;
        
        // Could move to failed sagas collection for history
        _activeSagas.Remove(sagaId);
      }
    }

    _logger.LogWarning("Failed export saga {SagaId}: {ErrorMessage}", sagaId, errorMessage);
    await Task.CompletedTask;
  }

  public LegacyExportSaga? GetSaga(string sagaId)
  {
    lock (_lock)
    {
      return _activeSagas.TryGetValue(sagaId, out var saga) ? saga : null;
    }
  }

  public List<LegacyExportSaga> GetActiveSagas()
  {
    lock (_lock)
    {
      return _activeSagas.Values.ToList();
    }
  }
}

// Supporting model classes

public class ExportCoordinationPlan
{
  public List<ExportCoordinationStep> Steps { get; set; } = new();
  public int MaxParallelSteps { get; set; } = 3;
  public TimeSpan OverallTimeout { get; set; } = TimeSpan.FromHours(4);
}

public class ExportCoordinationStep
{
  public required string Name { get; set; }
  public required ExportDataType DataType { get; set; }
  public required ExportType ExportType { get; set; }
  public DateTimeOffset FromTimestamp { get; set; }
  public DateTimeOffset ToTimestamp { get; set; }
  public long FromSequence { get; set; }
  public bool IsCritical { get; set; } = true;
  public bool IsEnabled { get; set; } = true;
  public List<string> DependsOn { get; set; } = new();
  public List<string> EnablesDependentSteps { get; set; } = new();
  public TimeSpan Timeout { get; set; } = TimeSpan.FromHours(2);
}

public class LegacyExportSaga
{
  public required string SagaId { get; set; }
  public required string CorrelationId { get; set; }
  public required string ScheduleName { get; set; }
  public required ExportCoordinationPlan Plan { get; set; }
  public SagaState State { get; set; }
  public DateTimeOffset StartTime { get; set; }
  public DateTimeOffset? EndTime { get; set; }
  public DateTimeOffset LastUpdated { get; set; }
  public string? ErrorMessage { get; set; }
  public Dictionary<string, ExportStepResult> StepProgress { get; set; } = new();
}

public enum SagaState
{
  Running,
  Completed,
  Failed,
  Cancelled
}

public class ExportCoordinationResult
{
  public required string CorrelationId { get; set; }
  public required string SagaId { get; set; }
  public required string ScheduleName { get; set; }
  public bool Success { get; set; }
  public DateTimeOffset StartTime { get; set; }
  public DateTimeOffset? EndTime { get; set; }
  public Exception? Error { get; set; }
  public List<ExportStepResult> StepResults { get; set; } = new();
  public TimeSpan Duration => (EndTime ?? DateTimeOffset.UtcNow) - StartTime;
}

public class ExportStepResult
{
  public required string StepName { get; set; }
  public bool Success { get; set; }
  public DateTimeOffset StartTime { get; set; }
  public DateTimeOffset? EndTime { get; set; }
  public TimeSpan Duration { get; set; }
  public long RecordsProcessed { get; set; }
  public string? ErrorMessage { get; set; }
  public Exception? Exception { get; set; }
  public ComponentExportResult? ComponentResult { get; set; }
}