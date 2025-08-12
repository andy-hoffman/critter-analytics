using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Wolverine;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.Sagas;

/// <summary>
/// Handlers for export saga orchestration
/// </summary>
public class ExportSagaHandlers
{
  private readonly IEventStreamExporter _eventStreamExporter;
  private readonly IAggregateExporter _aggregateExporter;
  private readonly ITimeSeriesExporter _timeSeriesExporter;
  private readonly IExportStateTracker _stateTracker;
  private readonly IAnalyticsMetrics _metrics;
  private readonly ILogger<ExportSagaHandlers> _logger;

  public ExportSagaHandlers(
    IEventStreamExporter eventStreamExporter,
    IAggregateExporter aggregateExporter,
    ITimeSeriesExporter timeSeriesExporter,
    IExportStateTracker stateTracker,
    IAnalyticsMetrics metrics,
    ILogger<ExportSagaHandlers> logger)
  {
    _eventStreamExporter = eventStreamExporter;
    _aggregateExporter = aggregateExporter;
    _timeSeriesExporter = timeSeriesExporter;
    _stateTracker = stateTracker;
    _metrics = metrics;
    _logger = logger;
  }

  /// <summary>
  /// Handle export started event - kick off component exports
  /// </summary>
  public async Task Handle(ExportStarted @event, IMessageBus bus)
  {
    _logger.LogInformation("Export started for saga {SagaId}, triggering {ComponentCount} components", 
      @event.SagaId, @event.ComponentCount);

    // Record metrics
    _metrics.IncrementCounter("analytics.saga.started", new Dictionary<string, object>
    {
      ["schedule_name"] = @event.ScheduleName,
      ["export_type"] = @event.Type.ToString(),
      ["component_count"] = @event.ComponentCount
    });

    // Trigger component exports in parallel
    var tasks = new List<Task>();

    // Get saga details from the saga store to access configuration
    var sagaQuery = new LoadSagaQuery(@event.SagaId);
    await bus.SendAsync(sagaQuery);
  }

  /// <summary>
  /// Handle component export for event streams
  /// </summary>
  public async Task Handle(ExportEventStreams command, IMessageBus bus)
  {
    using var activity = new Activity("ExportEventStreams").Start();
    activity?.SetTag("saga_id", command.SagaId);
    activity?.SetTag("from_sequence", command.FromSequence);
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      _logger.LogInformation("Exporting event streams for saga {SagaId}", command.SagaId);

      var result = await _eventStreamExporter.ExportIncremental(
        command.From, 
        command.To, 
        command.FromSequence);

      stopwatch.Stop();
      
      // Send completion event
      await bus.SendAsync(new ComponentExportCompleted
      {
        SagaId = command.SagaId,
        ComponentType = "EventStreams",
        Result = result
      });

      _metrics.RecordHistogram("analytics.saga.component.duration", 
        stopwatch.ElapsedMilliseconds,
        new Dictionary<string, object>
        {
          ["component"] = "EventStreams",
          ["success"] = result.Success
        });
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Event stream export failed for saga {SagaId}", command.SagaId);
      
      // Send failure event
      await bus.SendAsync(new ComponentExportFailed
      {
        SagaId = command.SagaId,
        ComponentType = "EventStreams",
        Error = ex.Message,
        Exception = ex,
        Duration = stopwatch.Elapsed,
        RetryCount = command.RetryCount
      });

      _metrics.IncrementCounter("analytics.saga.component.failed", new Dictionary<string, object>
      {
        ["component"] = "EventStreams",
        ["error_type"] = ex.GetType().Name
      });
    }
  }

  /// <summary>
  /// Handle component export for aggregates
  /// </summary>
  public async Task Handle(ExportAggregates command, IMessageBus bus, AnalyticsOptions options)
  {
    using var activity = new Activity("ExportAggregates").Start();
    activity?.SetTag("saga_id", command.SagaId);
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      _logger.LogInformation("Exporting aggregates for saga {SagaId}", command.SagaId);

      // Export all configured aggregate types
      var aggregateTypes = options.AggregateTypes ?? new List<Type>();
      var results = await _aggregateExporter.ExportMultipleChanged(
        aggregateTypes, 
        command.From, 
        command.To);

      // Aggregate results
      var totalRecords = results.Sum(r => r.RecordCount);
      var success = results.All(r => r.Success);
      var aggregatedDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
      
      var result = new ComponentExportResult
      {
        Type = "Aggregates",
        Success = success,
        RecordCount = totalRecords,
        Duration = aggregatedDuration,
        Metadata = new Dictionary<string, object>
        {
          ["AggregateTypeCount"] = results.Count,
          ["SuccessfulExports"] = results.Count(r => r.Success),
          ["FailedExports"] = results.Count(r => !r.Success)
        }
      };

      stopwatch.Stop();
      
      // Send completion event
      await bus.SendAsync(new ComponentExportCompleted
      {
        SagaId = command.SagaId,
        ComponentType = "Aggregates",
        Result = result
      });

      _metrics.RecordHistogram("analytics.saga.component.duration", 
        stopwatch.ElapsedMilliseconds,
        new Dictionary<string, object>
        {
          ["component"] = "Aggregates",
          ["success"] = result.Success
        });
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Aggregate export failed for saga {SagaId}", command.SagaId);
      
      // Send failure event
      await bus.SendAsync(new ComponentExportFailed
      {
        SagaId = command.SagaId,
        ComponentType = "Aggregates",
        Error = ex.Message,
        Exception = ex,
        Duration = stopwatch.Elapsed,
        RetryCount = command.RetryCount
      });

      _metrics.IncrementCounter("analytics.saga.component.failed", new Dictionary<string, object>
      {
        ["component"] = "Aggregates",
        ["error_type"] = ex.GetType().Name
      });
    }
  }

  /// <summary>
  /// Handle component export for time series
  /// </summary>
  public async Task Handle(ExportTimeSeries command, IMessageBus bus)
  {
    using var activity = new Activity("ExportTimeSeries").Start();
    activity?.SetTag("saga_id", command.SagaId);
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      _logger.LogInformation("Exporting time series for saga {SagaId}", command.SagaId);

      var results = await _timeSeriesExporter.ExportLatestMetrics();
      
      // Aggregate results
      var totalRecords = results.Sum(r => r.RecordCount);
      var success = results.All(r => r.Success);
      var aggregatedDuration = TimeSpan.FromMilliseconds(results.Sum(r => r.Duration.TotalMilliseconds));
      
      var result = new ComponentExportResult
      {
        Type = "TimeSeries",
        Success = success,
        RecordCount = totalRecords,
        Duration = aggregatedDuration,
        Metadata = new Dictionary<string, object>
        {
          ["ExportTypeCount"] = results.Count,
          ["SuccessfulExports"] = results.Count(r => r.Success),
          ["FailedExports"] = results.Count(r => !r.Success)
        }
      };

      stopwatch.Stop();
      
      // Send completion event
      await bus.SendAsync(new ComponentExportCompleted
      {
        SagaId = command.SagaId,
        ComponentType = "TimeSeries",
        Result = result
      });

      _metrics.RecordHistogram("analytics.saga.component.duration", 
        stopwatch.ElapsedMilliseconds,
        new Dictionary<string, object>
        {
          ["component"] = "TimeSeries",
          ["success"] = result.Success
        });
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Time series export failed for saga {SagaId}", command.SagaId);
      
      // Send failure event
      await bus.SendAsync(new ComponentExportFailed
      {
        SagaId = command.SagaId,
        ComponentType = "TimeSeries",
        Error = ex.Message,
        Exception = ex,
        Duration = stopwatch.Elapsed,
        RetryCount = command.RetryCount
      });

      _metrics.IncrementCounter("analytics.saga.component.failed", new Dictionary<string, object>
      {
        ["component"] = "TimeSeries",
        ["error_type"] = ex.GetType().Name
      });
    }
  }

  /// <summary>
  /// Handle component retry
  /// </summary>
  public async Task Handle(ExportComponentRetry command, IMessageBus bus)
  {
    _logger.LogInformation("Retrying component {ComponentType} for saga {SagaId} (attempt {RetryCount})", 
      command.ComponentType, command.SagaId, command.RetryCount);

    // Schedule the appropriate component export with retry count
    switch (command.ComponentType)
    {
      case "EventStreams":
        await bus.ScheduleAsync(
          new ExportEventStreams { SagaId = command.SagaId, RetryCount = command.RetryCount },
          command.ScheduleDelay);
        break;
        
      case "Aggregates":
        await bus.ScheduleAsync(
          new ExportAggregates { SagaId = command.SagaId, RetryCount = command.RetryCount },
          command.ScheduleDelay);
        break;
        
      case "TimeSeries":
        await bus.ScheduleAsync(
          new ExportTimeSeries { SagaId = command.SagaId, RetryCount = command.RetryCount },
          command.ScheduleDelay);
        break;
        
      default:
        _logger.LogWarning("Unknown component type {ComponentType} for retry", command.ComponentType);
        break;
    }
  }

  /// <summary>
  /// Handle export completion
  /// </summary>
  public async Task Handle(ExportCompleted @event)
  {
    _logger.LogInformation("Export saga {SagaId} completed with state {State}", 
      @event.SagaId, @event.FinalState);

    // Save export checkpoint
    var checkpoint = new ExportCheckpoint
    {
      ScheduleName = @event.ScheduleName,
      Timestamp = @event.CompletedAt,
      EventSequence = 0, // This would come from the actual export results
      RecordCounts = new Dictionary<string, long>
      {
        ["TotalRecords"] = @event.TotalRecordCount
      }
    };

    await _stateTracker.SaveCheckpoint(checkpoint);

    // Record completion metrics
    _metrics.IncrementCounter("analytics.saga.completed", new Dictionary<string, object>
    {
      ["schedule_name"] = @event.ScheduleName,
      ["final_state"] = @event.FinalState.ToString(),
      ["success_rate"] = @event.SuccessRate
    });

    _metrics.RecordHistogram("analytics.saga.total_duration", 
      @event.Duration.TotalMilliseconds,
      new Dictionary<string, object>
      {
        ["schedule_name"] = @event.ScheduleName,
        ["final_state"] = @event.FinalState.ToString()
      });

    if (@event.FailedComponents.Any())
    {
      _logger.LogWarning("Export completed with failures in components: {FailedComponents}", 
        string.Join(", ", @event.FailedComponents));
    }
  }

  /// <summary>
  /// Handle scheduled export trigger - starts a new saga
  /// </summary>
  public async Task<StartExport> Handle(TriggerScheduledExport command, IExportStateTracker stateTracker)
  {
    _logger.LogInformation("Triggering scheduled export for {ScheduleName}", command.ScheduleName);

    // Get last checkpoint to determine from sequence
    var lastCheckpoint = await stateTracker.GetLastCheckpoint(command.ScheduleName);
    var fromSequence = lastCheckpoint?.EventSequence ?? 0;

    // Create start export command for saga
    return new StartExport
    {
      SagaId = Guid.NewGuid(),
      ScheduleName = command.ScheduleName,
      Type = command.ExportType,
      From = command.From,
      To = command.To,
      FromSequence = fromSequence,
      ToSequence = long.MaxValue, // Will export all available events
      IncludeEventStreams = command.IncludeEventStreams,
      IncludeAggregates = command.IncludeAggregates,
      IncludeTimeSeries = command.IncludeTimeSeries,
      Metadata = new Dictionary<string, object>
      {
        ["TriggeredAt"] = DateTime.UtcNow,
        ["TriggerType"] = command.TriggerType
      }
    };
  }
}

/// <summary>
/// Command to trigger a scheduled export
/// </summary>
public record TriggerScheduledExport
{
  public string ScheduleName { get; init; } = string.Empty;
  public ExportType ExportType { get; init; }
  public DateTime From { get; init; }
  public DateTime To { get; init; }
  public bool IncludeEventStreams { get; init; } = true;
  public bool IncludeAggregates { get; init; } = true;
  public bool IncludeTimeSeries { get; init; } = true;
  public string TriggerType { get; init; } = "Scheduled";
}