using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.ErrorHandling;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Exceptions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Messages;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Handler for full export operations
/// </summary>
public class RunFullExportHandler
{
  private readonly IEventStreamExporter _eventStreamExporter;
  private readonly IAggregateExporter _aggregateExporter;
  private readonly ITimeSeriesExporter _timeSeriesExporter;
  private readonly IExportStateTracker _stateTracker;
  private readonly IMessageBus _messageBus;
  private readonly ILogger<RunFullExportHandler> _logger;
  private readonly ScheduleTrackingService _scheduleTracker;
  private readonly ExportExecutionLockService _executionLock;

  public RunFullExportHandler(
    IEventStreamExporter eventStreamExporter,
    IAggregateExporter aggregateExporter,
    ITimeSeriesExporter timeSeriesExporter,
    IExportStateTracker stateTracker,
    IMessageBus messageBus,
    ILogger<RunFullExportHandler> logger,
    ScheduleTrackingService scheduleTracker,
    ExportExecutionLockService executionLock)
  {
    _eventStreamExporter = eventStreamExporter;
    _aggregateExporter = aggregateExporter;
    _timeSeriesExporter = timeSeriesExporter;
    _stateTracker = stateTracker;
    _messageBus = messageBus;
    _logger = logger;
    _scheduleTracker = scheduleTracker;
    _executionLock = executionLock;
  }

  /// <summary>
  /// Handle full export command with coordination across multiple exporters
  /// Error handling is configured globally in WolverineAnalyticsExtensions
  /// </summary>
  public async Task Handle(RunFullExport command, IMessageContext context)
  {
    var executionId = Guid.NewGuid().ToString("N")[..8];
    using var activity = new Activity("FullExport").Start();
    activity?.SetTag("export.schedule", command.ScheduleName);
    activity?.SetTag("export.correlation", command.CorrelationId);
    activity?.SetTag("export.execution", executionId);

    _logger.LogInformation("Starting full export for schedule {ScheduleName} (Execution: {ExecutionId}, Correlation: {CorrelationId})",
      command.ScheduleName, executionId, command.CorrelationId);

    // Check if we can acquire execution lock (prevent concurrent runs)
    if (!await _executionLock.TryAcquireLock(command.ScheduleName, executionId))
    {
      _logger.LogWarning("Full export for {ScheduleName} is already running, skipping this execution",
        command.ScheduleName);
      return;
    }

    var stopwatch = Stopwatch.StartNew();
    var startTime = DateTimeOffset.UtcNow;
    var results = new List<ComponentExportResult>();
    var progressReporter = new ProgressReporter(_messageBus, command, _logger);

    try
    {
      // Circuit breaker is now handled at the Wolverine endpoint level

      var schedule = await _scheduleTracker.GetSchedule(command.ScheduleName);
      var dataTypesToExport = GetDataTypesToExport(command, schedule);

      await progressReporter.ReportProgress("Starting", 0, dataTypesToExport.Count);

      var currentStep = 0;

      // Execute exports in sequence with progress reporting
      foreach (var dataType in dataTypesToExport)
      {
        await progressReporter.ReportProgress($"Exporting {dataType}", 
          (double)currentStep / dataTypesToExport.Count * 100, dataTypesToExport.Count);

        using var cts = new CancellationTokenSource(TimeSpan.FromHours(4));
        var result = await ExecuteDataTypeExport(dataType, command, cts.Token);
        results.Add(result);

        if (!result.Success)
        {
          _logger.LogError("Failed to export {DataType} for schedule {ScheduleName}: {Error}",
            dataType, command.ScheduleName, result.ErrorMessage);
          
          // Continue with other exports but mark overall as partial failure
        }

        currentStep++;
      }

      var overallSuccess = results.All(r => r.Success);
      var totalRecords = results.Sum(r => r.RecordCount);

      // Save checkpoint
      await _stateTracker.SaveCheckpoint(new ExportCheckpoint
      {
        ScheduleName = command.ScheduleName,
        Timestamp = command.ToTimestamp,
        EventSequence = results.Where(r => r.Type == "EventStreams").FirstOrDefault()?.LastSequence ?? 0,
        RecordCounts = results.ToDictionary(r => r.Type, r => r.RecordCount)
      });

      stopwatch.Stop();

      await progressReporter.ReportProgress("Completed", 100, dataTypesToExport.Count);

      // Schedule next occurrence if this was scheduled (not manual)
      if (!command.ManuallyTriggered)
      {
        await ScheduleNextOccurrence(command, context);
      }

      // Publish completion or failure event
      if (overallSuccess)
      {
        await _messageBus.PublishAsync(new ExportCompleted
        {
          CorrelationId = command.CorrelationId,
          ScheduleName = command.ScheduleName,
          ExportType = ExportType.Full,
          Result = new ExportResult
          {
            Success = true,
            Results = results
          },
          Duration = stopwatch.Elapsed,
          StartedAt = startTime,
          ManuallyTriggered = command.ManuallyTriggered,
          TriggeredBy = command.TriggeredBy,
          Metrics = CreateMetrics(results, stopwatch.Elapsed)
        });

        // Success is automatically tracked by Wolverine
      }
      else
      {
        var failedResults = results.Where(r => !r.Success).ToList();
        var firstFailure = failedResults.FirstOrDefault();
        
        await _messageBus.PublishAsync(new ExportFailed
        {
          CorrelationId = command.CorrelationId,
          ScheduleName = command.ScheduleName,
          ExportType = ExportType.Full,
          Exception = firstFailure?.Exception ?? new Exception("Partial export failure"),
          ErrorMessage = $"Failed to export {failedResults.Count} out of {results.Count} data types",
          Category = Critter.Analytics.Wolverine.Messages.ExportErrorCategory.Unknown,
          IsTransient = true,
          AttemptNumber = 1, // Wolverine doesn't expose attempt number directly
          MaxRetries = 3,
          Duration = stopwatch.Elapsed,
          StartedAt = startTime,
          ManuallyTriggered = command.ManuallyTriggered,
          TriggeredBy = command.TriggeredBy,
          PartialResult = new ExportResult
          {
            Success = false,
            Results = results
          }
        });

        // Failure is automatically handled by Wolverine error policies
      }

      _logger.LogInformation("Full export completed for {ScheduleName}: {TotalRecords} records, {SuccessCount}/{TotalCount} exporters succeeded in {Duration}ms",
        command.ScheduleName, totalRecords, results.Count(r => r.Success), results.Count, stopwatch.ElapsedMilliseconds);
    }
    catch (Exception ex)
    {
      stopwatch.Stop();

      // Failure is automatically handled by Wolverine error policies

      // Publish failure event
      await _messageBus.PublishAsync(new ExportFailed
      {
        CorrelationId = command.CorrelationId,
        ScheduleName = command.ScheduleName,
        ExportType = ExportType.Full,
        Exception = ex,
        ErrorMessage = ex.Message,
        Category = (Critter.Analytics.Wolverine.Messages.ExportErrorCategory)ClassifyError(ex),
        IsTransient = IsTransientError(ex),
        AttemptNumber = 1, // Wolverine doesn't expose attempt number directly
        MaxRetries = 3,
        Duration = stopwatch.Elapsed,
        StartedAt = startTime,
        ManuallyTriggered = command.ManuallyTriggered,
        TriggeredBy = command.TriggeredBy,
        PartialResult = results.Any() ? new ExportResult
        {
          Success = false,
          Results = results
        } : null,
        Context = new FailureContext
        {
          Stage = "FullExport",
          Component = "RunFullExportHandler",
          Operation = "Handle",
          RecordsProcessed = results.Sum(r => r.RecordCount)
        }
      });

      _logger.LogError(ex, "Full export failed for {ScheduleName} after {Duration}ms",
        command.ScheduleName, stopwatch.ElapsedMilliseconds);

      throw;
    }
    finally
    {
      await _executionLock.ReleaseLock(command.ScheduleName, executionId);
    }
  }

  private List<ExportDataType> GetDataTypesToExport(RunFullExport command, ScheduleDefinition? schedule)
  {
    if (command.IncludeAllTypes)
    {
      return new List<ExportDataType>
      {
        ExportDataType.EventStreams,
        ExportDataType.Aggregates,
        ExportDataType.TimeSeries
      };
    }

    if (command.DataTypes.Any())
    {
      return command.DataTypes;
    }

    // Use schedule metadata to determine what to export
    var dataTypes = new List<ExportDataType>();
    
    if (schedule?.Metadata.GetValueOrDefault("IncludeEventStreams") == "True")
      dataTypes.Add(ExportDataType.EventStreams);
    
    if (schedule?.Metadata.GetValueOrDefault("IncludeAggregates") == "True")
      dataTypes.Add(ExportDataType.Aggregates);
    
    if (schedule?.Metadata.GetValueOrDefault("IncludeTimeSeries") == "True")
      dataTypes.Add(ExportDataType.TimeSeries);

    return dataTypes.Any() ? dataTypes : new List<ExportDataType> { ExportDataType.EventStreams };
  }

  private async Task<ComponentExportResult> ExecuteDataTypeExport(
    ExportDataType dataType,
    RunFullExport command,
    CancellationToken cancellationToken)
  {
    // Execute the export directly - retry is now handled by Wolverine attributes at the handler level
    return dataType switch
    {
      ExportDataType.EventStreams => await _eventStreamExporter.ExportFull(
        command.FromTimestamp, command.ToTimestamp, cancellationToken),
      
      ExportDataType.Aggregates => await ExportAllAggregates(cancellationToken),
      
      ExportDataType.TimeSeries => await ExportAllTimeSeries(command.FromTimestamp, command.ToTimestamp, cancellationToken),
      
      _ => throw new ArgumentException($"Unknown export data type: {dataType}")
    };
  }


  /// <summary>
  /// Export all configured aggregate types for full export
  /// </summary>
  private async Task<ComponentExportResult> ExportAllAggregates(CancellationToken cancellationToken)
  {
    try
    {
      // For a full export, we want to export snapshots of all configured aggregate types
      // We'll get the configured types from the schedule tracker or use a default empty list
      var schedule = await _scheduleTracker.GetSchedule("default"); // Use a fallback schedule name
      var aggregateTypes = GetConfiguredAggregateTypes(schedule);

      if (!aggregateTypes.Any())
      {
        _logger.LogInformation("No aggregate types configured for export, skipping aggregate export");
        return new ComponentExportResult
        {
          Type = "Aggregates",
          Success = true,
          RecordCount = 0,
          Duration = TimeSpan.Zero,
          FileCount = 0
        };
      }

      var results = await _aggregateExporter.ExportMultipleSnapshots(aggregateTypes, cancellationToken);
      
      // Combine results into a single ComponentExportResult
      var totalDuration = TimeSpan.FromTicks(results.Sum(r => r.Duration.Ticks));
      return new ComponentExportResult
      {
        Type = "Aggregates",
        Success = results.All(r => r.Success),
        RecordCount = results.Sum(r => r.RecordCount),
        Duration = totalDuration,
        FileCount = results.Sum(r => r.FileCount ?? 0),
        ErrorMessage = results.All(r => r.Success) 
          ? null
          : $"Exported {results.Count(r => r.Success)}/{results.Count} aggregate types successfully",
        Exception = results.FirstOrDefault(r => !r.Success)?.Exception
      };
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to export aggregates");
      return new ComponentExportResult
      {
        Type = "Aggregates",
        Success = false,
        RecordCount = 0,
        Duration = TimeSpan.Zero,
        FileCount = 0,
        ErrorMessage = $"Failed to export aggregates: {ex.Message}",
        Exception = ex
      };
    }
  }

  /// <summary>
  /// Export all configured time series metrics for the specified time range
  /// </summary>
  private async Task<ComponentExportResult> ExportAllTimeSeries(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken)
  {
    try
    {
      // For time series, we export metrics within the specified time range
      var schedule = await _scheduleTracker.GetSchedule("default"); // Use a fallback schedule name
      var timeSeriesTypes = GetConfiguredTimeSeriesTypes(schedule);

      if (!timeSeriesTypes.Any())
      {
        _logger.LogInformation("No time series types configured for export, skipping time series export");
        return new ComponentExportResult
        {
          Type = "TimeSeries",
          Success = true,
          RecordCount = 0,
          Duration = TimeSpan.Zero,
          FileCount = 0
        };
      }

      var results = await _timeSeriesExporter.ExportMultipleMetrics(timeSeriesTypes, from, to, cancellationToken);
      
      // Combine results into a single ComponentExportResult
      var totalDuration = TimeSpan.FromTicks(results.Sum(r => r.Duration.Ticks));
      return new ComponentExportResult
      {
        Type = "TimeSeries",
        Success = results.All(r => r.Success),
        RecordCount = results.Sum(r => r.RecordCount),
        Duration = totalDuration,
        FileCount = results.Sum(r => r.FileCount ?? 0),
        ErrorMessage = results.All(r => r.Success) 
          ? null
          : $"Exported {results.Count(r => r.Success)}/{results.Count} time series types successfully",
        Exception = results.FirstOrDefault(r => !r.Success)?.Exception
      };
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to export time series metrics");
      return new ComponentExportResult
      {
        Type = "TimeSeries",
        Success = false,
        RecordCount = 0,
        Duration = TimeSpan.Zero,
        FileCount = 0,
        ErrorMessage = $"Failed to export time series: {ex.Message}",
        Exception = ex
      };
    }
  }

  /// <summary>
  /// Get configured aggregate types from schedule metadata or return empty list
  /// </summary>
  private List<Type> GetConfiguredAggregateTypes(ScheduleDefinition? schedule)
  {
    // For now, return an empty list since we don't have configuration implemented yet
    // In a full implementation, this would read from configuration or schedule metadata
    return new List<Type>();
  }

  /// <summary>
  /// Get configured time series types from schedule metadata or return empty list
  /// </summary>
  private List<Type> GetConfiguredTimeSeriesTypes(ScheduleDefinition? schedule)
  {
    // For now, return an empty list since we don't have configuration implemented yet
    // In a full implementation, this would read from configuration or schedule metadata
    return new List<Type>();
  }

  private async Task ScheduleNextOccurrence(RunFullExport command, IMessageContext context)
  {
    try
    {
      var schedule = await _scheduleTracker.GetSchedule(command.ScheduleName);
      if (schedule == null)
      {
        _logger.LogWarning("Schedule {ScheduleName} not found for next occurrence scheduling", command.ScheduleName);
        return;
      }

      var nextOccurrence = CalculateNextOccurrence(schedule);

      var nextCommand = new RunFullExport
      {
        ScheduleName = command.ScheduleName,
        FromTimestamp = command.FromTimestamp, // Full exports typically use same range
        ToTimestamp = nextOccurrence, // Update to next occurrence
        CorrelationId = Guid.NewGuid().ToString(),
        IncludeAllTypes = command.IncludeAllTypes,
        DataTypes = command.DataTypes
      };

      await context.ScheduleAsync(nextCommand, nextOccurrence);

      _logger.LogDebug("Scheduled next full export for {ScheduleName} at {NextOccurrence}",
        command.ScheduleName, nextOccurrence);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to schedule next occurrence for {ScheduleName}", command.ScheduleName);
      // Don't re-throw - we don't want scheduling failures to fail the export
    }
  }

  private DateTimeOffset CalculateNextOccurrence(ScheduleDefinition schedule)
  {
    // This would normally use NCrontab to calculate next occurrence
    // For now, use a simple daily interval for full exports
    return DateTimeOffset.UtcNow.AddDays(1);
  }

  private ExportMetrics CreateMetrics(List<ComponentExportResult> results, TimeSpan duration)
  {
    var totalRecords = results.Sum(r => r.RecordCount);
    
    return new ExportMetrics
    {
      TotalRecordsProcessed = totalRecords,
      RecordsPerSecond = duration.TotalSeconds > 0 ? totalRecords / duration.TotalSeconds : 0,
      FilesWritten = results.Sum(r => r.FileCount ?? 0),
      RetryCount = 0, // Retry count is now managed by Wolverine internally
      DatabaseTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.5), // Estimate
      TransformationTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.3), // Estimate
      WriteTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.2) // Estimate
    };
  }

  private static Core.Exceptions.ExportErrorCategory ClassifyError(Exception ex)
  {
    // Use the structured exception hierarchy
    if (ex is AnalyticsException analyticsEx)
    {
      return analyticsEx.Category;
    }
    
    // Wrap non-analytics exceptions using the helper
    var wrappedException = ExceptionWrapper.WrapException(ex, "full-export");
    return wrappedException.Category;
  }

  private static bool IsTransientError(Exception ex)
  {
    // Use the structured exception hierarchy
    if (ex is AnalyticsException analyticsEx)
    {
      return analyticsEx.IsTransient;
    }
    
    // Wrap non-analytics exceptions and check transient status
    var wrappedException = ExceptionWrapper.WrapException(ex, "full-export");
    return wrappedException.IsTransient;
  }
}

/// <summary>
/// Helper class for reporting progress on long-running full exports
/// </summary>
public class ProgressReporter
{
  private readonly IMessageBus _messageBus;
  private readonly RunFullExport _command;
  private readonly ILogger _logger;

  public ProgressReporter(IMessageBus messageBus, RunFullExport command, ILogger logger)
  {
    _messageBus = messageBus;
    _command = command;
    _logger = logger;
  }

  public async Task ReportProgress(string stage, double percentComplete, int totalStages)
  {
    try
    {
      await _messageBus.PublishAsync(new FullExportProgress
      {
        CorrelationId = _command.CorrelationId,
        ScheduleName = _command.ScheduleName,
        Stage = stage,
        PercentComplete = percentComplete
      });

      _logger.LogDebug("Progress for {ScheduleName}: {Stage} - {Percent:F1}%", 
        _command.ScheduleName, stage, percentComplete);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Failed to report progress for {ScheduleName}", _command.ScheduleName);
      // Don't throw - progress reporting failures shouldn't fail the export
    }
  }
}