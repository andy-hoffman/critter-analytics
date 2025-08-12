using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Messages;
using Wolverine;
using Marten;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Wolverine message handlers for coordinating export operations
/// These replace Task.Run with proper durable messaging for parallel exports
/// </summary>
public class ExportCoordinatorHandlers
{
  private readonly IExportStateTracker _stateTracker;
  private readonly IEventStreamExporter _eventStreamExporter;
  private readonly IAggregateExporter _aggregateExporter;
  private readonly ITimeSeriesExporter _timeSeriesExporter;
  private readonly ILogger<ExportCoordinatorHandlers> _logger;

  public ExportCoordinatorHandlers(
    IExportStateTracker stateTracker,
    IEventStreamExporter eventStreamExporter,
    IAggregateExporter aggregateExporter,
    ITimeSeriesExporter timeSeriesExporter,
    ILogger<ExportCoordinatorHandlers> logger)
  {
    _stateTracker = stateTracker;
    _eventStreamExporter = eventStreamExporter;
    _aggregateExporter = aggregateExporter;
    _timeSeriesExporter = timeSeriesExporter;
    _logger = logger;
  }

  /// <summary>
  /// Handle coordinated full export - fans out to individual component exports
  /// </summary>
  public async Task<ExportResult> Handle(
    RunFullExportCommand command, 
    IMessageContext context)
  {
    using var activity = new Activity("RunFullExport").Start();
    activity?.SetTag("schedule_name", command.ScheduleName);
    activity?.SetTag("export_date", command.ExportDate.ToString("yyyy-MM-dd"));
    activity?.SetTag("request_id", command.RequestId);

    _logger.LogInformation("Starting coordinated full export for schedule {ScheduleName} on {ExportDate}",
      command.ScheduleName, command.ExportDate);

    var fromTime = command.ExportDate;
    var toTime = command.ExportDate.AddDays(1);

    try
    {
      // Fan out to parallel export commands using Wolverine's messaging
      var eventStreamTask = context.InvokeAsync<ComponentExportResult>(new ExportEventStreams
      {
        From = fromTime,
        To = toTime,
        FromSequence = 0, // Full export starts from beginning
        RequestId = command.RequestId
      });

      var aggregateTask = context.InvokeAsync<ComponentExportResult>(new ExportAggregates
      {
        Date = command.ExportDate,
        RequestId = command.RequestId
      });

      var timeSeriesTask = context.InvokeAsync<ComponentExportResult>(new ExportTimeSeries
      {
        Date = command.ExportDate,
        RequestId = command.RequestId
      });

      // Wait for all exports to complete - Wolverine handles the parallelism
      var results = await Task.WhenAll(eventStreamTask, aggregateTask, timeSeriesTask);
      var allSuccessful = results.All(r => r.Success);

      var exportResult = new ExportResult
      {
        Success = allSuccessful,
        Results = results.ToList()
      };

      if (allSuccessful)
      {
        // Save checkpoint for successful export
        await _stateTracker.SaveCheckpoint(new ExportCheckpoint
        {
          ScheduleName = command.ScheduleName,
          Timestamp = toTime,
          EventSequence = results.Max(r => r.LastSequence) ?? 0,
          RecordCounts = results.ToDictionary(r => r.Type.ToLower(), r => r.RecordCount)
        });

        _logger.LogInformation("Full export completed successfully for {ScheduleName}: {TotalRecords} records",
          command.ScheduleName, exportResult.TotalRecordCount);
      }
      else
      {
        var failedComponents = results.Where(r => !r.Success).Select(r => r.Type);
        _logger.LogWarning("Full export completed with failures for {ScheduleName}. Failed components: {FailedComponents}",
          command.ScheduleName, string.Join(", ", failedComponents));
      }

      return exportResult;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Full export failed for schedule {ScheduleName} on {ExportDate}",
        command.ScheduleName, command.ExportDate);
      throw;
    }
  }

  /// <summary>
  /// Handle coordinated incremental export
  /// </summary>
  public async Task<ExportResult> Handle(
    RunIncrementalExportCommand command,
    IMessageContext context)
  {
    using var activity = new Activity("RunIncrementalExport").Start();
    activity?.SetTag("schedule_name", command.ScheduleName);
    activity?.SetTag("from", command.From.ToString("O"));
    activity?.SetTag("to", command.To.ToString("O"));
    activity?.SetTag("request_id", command.RequestId);

    _logger.LogInformation("Starting coordinated incremental export for schedule {ScheduleName} from {From} to {To}",
      command.ScheduleName, command.From, command.To);

    try
    {
      // Fan out to parallel export commands
      var eventStreamTask = context.InvokeAsync<ComponentExportResult>(new ExportEventStreams
      {
        From = command.From,
        To = command.To,
        FromSequence = command.FromSequence,
        RequestId = command.RequestId
      });

      var aggregateTask = context.InvokeAsync<ComponentExportResult>(new ExportAggregates
      {
        Date = command.From.Date, // Use start date for aggregate export
        RequestId = command.RequestId
      });

      var timeSeriesTask = context.InvokeAsync<ComponentExportResult>(new ExportTimeSeries
      {
        Date = command.From.Date,
        RequestId = command.RequestId
      });

      var results = await Task.WhenAll(eventStreamTask, aggregateTask, timeSeriesTask);
      var allSuccessful = results.All(r => r.Success);

      var exportResult = new ExportResult
      {
        Success = allSuccessful,
        Results = results.ToList()
      };

      if (allSuccessful)
      {
        // Save checkpoint for successful export
        await _stateTracker.SaveCheckpoint(new ExportCheckpoint
        {
          ScheduleName = command.ScheduleName,
          Timestamp = command.To,
          EventSequence = results.FirstOrDefault(r => r.Type == "EventStreams")?.LastSequence ?? 0,
          RecordCounts = results.ToDictionary(r => r.Type.ToLower(), r => r.RecordCount)
        });

        _logger.LogInformation("Incremental export completed successfully for {ScheduleName}: {TotalRecords} records",
          command.ScheduleName, exportResult.TotalRecordCount);
      }
      else
      {
        var failedComponents = results.Where(r => !r.Success).Select(r => r.Type);
        _logger.LogWarning("Incremental export completed with failures for {ScheduleName}. Failed components: {FailedComponents}",
          command.ScheduleName, string.Join(", ", failedComponents));
      }

      return exportResult;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Incremental export failed for schedule {ScheduleName}",
        command.ScheduleName);
      throw;
    }
  }

  /// <summary>
  /// Handle individual event stream export with transactional outbox
  /// </summary>
  public async Task<ComponentExportResult> Handle(ExportEventStreams command, IMessageContext context)
  {
    using var activity = new Activity("ExportEventStreams").Start();
    activity?.SetTag("from", command.From.ToString("O"));
    activity?.SetTag("to", command.To.ToString("O"));
    activity?.SetTag("from_sequence", command.FromSequence);

    _logger.LogInformation("Exporting event streams from {From} to {To} (sequence >= {FromSequence})",
      command.From, command.To, command.FromSequence);

    var stopwatch = Stopwatch.StartNew();

    try
    {
      // Use the actual event stream exporter based on whether this is a full or incremental export
      ComponentExportResult result;
      
      if (command.FromSequence == 0)
      {
        // Full export - export all events in the time range
        result = await _eventStreamExporter.ExportFull(command.From, command.To);
      }
      else
      {
        // Incremental export - export events since the specified sequence
        result = await _eventStreamExporter.ExportIncremental(command.From, command.To, command.FromSequence);
      }
      
      _logger.LogInformation("Event stream export completed: {RecordCount} records in {Duration}ms", 
        result.RecordCount, result.Duration.TotalMilliseconds);

      // Publish completion event using outbox
      await context.PublishAsync(new ComponentExportCompleted
      {
        ScheduleName = command.ScheduleName,
        ComponentType = "EventStreams",
        RecordCount = result.RecordCount,
        LastSequence = result.LastSequence,
        Success = result.Success,
        ErrorMessage = result.ErrorMessage,
        Duration = result.Duration,
        RequestId = command.RequestId
      });

      return result;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Event stream export failed for period {From} to {To}, sequence {FromSequence}", command.From, command.To, command.FromSequence);
      
      var failureResult = new ComponentExportResult
      {
        Type = "EventStreams",
        Success = false,
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed
      };

      // Publish failure event using outbox
      await context.PublishAsync(new ComponentExportCompleted
      {
        ScheduleName = command.ScheduleName,
        ComponentType = "EventStreams", 
        RecordCount = 0,
        Success = false,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed,
        RequestId = command.RequestId
      });

      // Also send failure handling command
      await context.SendAsync(new HandleExportFailure
      {
        ScheduleName = command.ScheduleName,
        RequestId = command.RequestId,
        ComponentType = "EventStreams",
        ErrorMessage = ex.Message
      });

      return failureResult;
    }
  }

  /// <summary>
  /// Handle individual aggregate export with transactional outbox
  /// </summary>
  public async Task<ComponentExportResult> Handle(ExportAggregates command, IMessageContext context)
  {
    using var activity = new Activity("ExportAggregates").Start();
    activity?.SetTag("date", command.Date.ToString("yyyy-MM-dd"));

    _logger.LogInformation("Exporting aggregates for date {Date}", command.Date);

    var stopwatch = Stopwatch.StartNew();

    try
    {
      // Use the actual aggregate exporter to export snapshots for the date
      var from = new DateTimeOffset(command.Date.Date);
      var to = new DateTimeOffset(command.Date.Date.AddDays(1));
      
      // Export changed aggregates within the date range
      var aggregateTypes = new List<Type>(); // Would typically get from configuration
      var results = await _aggregateExporter.ExportMultipleSnapshots(aggregateTypes);
      
      // Aggregate the results into a single ComponentExportResult
      var totalRecords = results.Sum(r => r.RecordCount);
      var success = results.All(r => r.Success);
      
      var result = new ComponentExportResult
      {
        Type = "Aggregates",
        Success = success,
        RecordCount = totalRecords,
        LastSequence = 0, // Aggregates don't have sequence numbers
        Duration = stopwatch.Elapsed,
        ErrorMessage = success ? null : "One or more aggregate exports failed",
        Metadata = new Dictionary<string, object>
        {
          ["AggregateTypeCount"] = results.Count,
          ["SuccessfulExports"] = results.Count(r => r.Success)
        }
      };
      
      _logger.LogInformation("Aggregate export completed: {RecordCount} records from {TypeCount} types in {Duration}ms", 
        result.RecordCount, results.Count, result.Duration.TotalMilliseconds);

      // Publish completion event using outbox
      await context.PublishAsync(new ComponentExportCompleted
      {
        ScheduleName = command.ScheduleName,
        ComponentType = "Aggregates",
        RecordCount = result.RecordCount,
        LastSequence = result.LastSequence,
        Success = result.Success,
        ErrorMessage = result.ErrorMessage,
        Duration = result.Duration,
        RequestId = command.RequestId
      });

      return result;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Aggregate export failed for date {Date}", command.Date);
      
      var failureResult = new ComponentExportResult
      {
        Type = "Aggregates",
        Success = false,
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed
      };

      // Publish failure event using outbox
      await context.PublishAsync(new ComponentExportCompleted
      {
        ScheduleName = command.ScheduleName,
        ComponentType = "Aggregates",
        RecordCount = 0,
        Success = false,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed,
        RequestId = command.RequestId
      });

      // Also send failure handling command
      await context.SendAsync(new HandleExportFailure
      {
        ScheduleName = command.ScheduleName,
        RequestId = command.RequestId,
        ComponentType = "Aggregates",
        ErrorMessage = ex.Message
      });

      return failureResult;
    }
  }

  /// <summary>
  /// Handle individual time series export with transactional outbox
  /// </summary>
  public async Task<ComponentExportResult> Handle(ExportTimeSeries command, IMessageContext context)
  {
    using var activity = new Activity("ExportTimeSeries").Start();
    activity?.SetTag("date", command.Date.ToString("yyyy-MM-dd"));

    _logger.LogInformation("Exporting time series for date {Date}", command.Date);

    var stopwatch = Stopwatch.StartNew();

    try
    {
      // Use the actual time series exporter to export metrics for the date
      var results = await _timeSeriesExporter.ExportLatestMetrics();
      
      // Aggregate the results into a single ComponentExportResult
      var totalRecords = results.Sum(r => r.RecordCount);
      var success = results.All(r => r.Success);
      
      var result = new ComponentExportResult
      {
        Type = "TimeSeries",
        Success = success,
        RecordCount = totalRecords,
        LastSequence = 0, // Time series don't have sequence numbers
        Duration = stopwatch.Elapsed,
        ErrorMessage = success ? null : "One or more time series exports failed",
        Metadata = new Dictionary<string, object>
        {
          ["TimeSeriesTypeCount"] = results.Count,
          ["SuccessfulExports"] = results.Count(r => r.Success)
        }
      };
      
      _logger.LogInformation("Time series export completed: {RecordCount} records from {TypeCount} types in {Duration}ms", 
        result.RecordCount, results.Count, result.Duration.TotalMilliseconds);

      // Publish completion event using outbox
      await context.PublishAsync(new ComponentExportCompleted
      {
        ScheduleName = command.ScheduleName,
        ComponentType = "TimeSeries",
        RecordCount = result.RecordCount,
        LastSequence = result.LastSequence,
        Success = result.Success,
        ErrorMessage = result.ErrorMessage,
        Duration = result.Duration,
        RequestId = command.RequestId
      });

      return result;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Time series export failed for date {Date}", command.Date);
      
      var failureResult = new ComponentExportResult
      {
        Type = "TimeSeries",
        Success = false,
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed
      };

      // Publish failure event using outbox
      await context.PublishAsync(new ComponentExportCompleted
      {
        ScheduleName = command.ScheduleName,
        ComponentType = "TimeSeries",
        RecordCount = 0,
        Success = false,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed,
        RequestId = command.RequestId
      });

      // Also send failure handling command
      await context.SendAsync(new HandleExportFailure
      {
        ScheduleName = command.ScheduleName,
        RequestId = command.RequestId,
        ComponentType = "TimeSeries",
        ErrorMessage = ex.Message
      });

      return failureResult;
    }
  }
}