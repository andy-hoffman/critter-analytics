using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.ErrorHandling;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Exceptions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Messages;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Handler for incremental export operations
/// </summary>
public class RunIncrementalExportHandler
{
  private readonly IEventStreamExporter _eventStreamExporter;
  private readonly IExportStateTracker _stateTracker;
  private readonly IMessageBus _messageBus;
  private readonly ILogger<RunIncrementalExportHandler> _logger;
  private readonly ScheduleTrackingService _scheduleTracker;
  private readonly ExportExecutionLockService _executionLock;

  public RunIncrementalExportHandler(
    IEventStreamExporter eventStreamExporter,
    IExportStateTracker stateTracker,
    IMessageBus messageBus,
    ILogger<RunIncrementalExportHandler> logger,
    ScheduleTrackingService scheduleTracker,
    ExportExecutionLockService executionLock)
  {
    _eventStreamExporter = eventStreamExporter;
    _stateTracker = stateTracker;
    _messageBus = messageBus;
    _logger = logger;
    _scheduleTracker = scheduleTracker;
    _executionLock = executionLock;
  }

  /// <summary>
  /// Handle incremental export command with Wolverine's built-in retry and circuit breaker
  /// Error handling is configured globally in WolverineAnalyticsExtensions
  /// </summary>
  public async Task Handle(RunIncrementalExport command, IMessageContext context)
  {
    var executionId = Guid.NewGuid().ToString("N")[..8];
    using var activity = new Activity("IncrementalExport").Start();
    activity?.SetTag("export.schedule", command.ScheduleName);
    activity?.SetTag("export.correlation", command.CorrelationId);
    activity?.SetTag("export.execution", executionId);

    _logger.LogInformation("Starting incremental export for schedule {ScheduleName} (Execution: {ExecutionId}, Correlation: {CorrelationId})",
      command.ScheduleName, executionId, command.CorrelationId);

    // Check if we can acquire execution lock (prevent concurrent runs)
    if (!await _executionLock.TryAcquireLock(command.ScheduleName, executionId))
    {
      _logger.LogWarning("Incremental export for {ScheduleName} is already running, skipping this execution",
        command.ScheduleName);
      return;
    }

    var stopwatch = Stopwatch.StartNew();
    var startTime = DateTimeOffset.UtcNow;

    try
    {
      // Circuit breaker is now handled at the Wolverine endpoint level

      // Get last checkpoint
      var lastCheckpoint = await _stateTracker.GetLastCheckpoint(command.ScheduleName);
      var fromSequence = Math.Max(command.FromSequence, lastCheckpoint?.EventSequence ?? 0);

      _logger.LogDebug("Incremental export from sequence {FromSequence} between {From} and {To}",
        fromSequence, command.FromTimestamp, command.ToTimestamp);

      // Execute export - retry is now handled by Wolverine attributes
      using var cts = new CancellationTokenSource(TimeSpan.FromHours(2));
      var result = await _eventStreamExporter.ExportIncremental(
        command.FromTimestamp,
        command.ToTimestamp,
        fromSequence,
        cts.Token);

      // Save checkpoint
      if (result.Success)
      {
        await _stateTracker.SaveCheckpoint(new ExportCheckpoint
        {
          ScheduleName = command.ScheduleName,
          Timestamp = command.ToTimestamp,
          EventSequence = result.LastSequence ?? fromSequence,
          RecordCounts = new Dictionary<string, long>
          {
            ["EventStreams"] = result.RecordCount
          }
        });
      }

      stopwatch.Stop();

      // Schedule next occurrence if this was scheduled (not manual)
      if (!command.ManuallyTriggered)
      {
        await ScheduleNextOccurrence(command, context);
      }

      // Publish completion event
      await _messageBus.PublishAsync(new ExportCompleted
      {
        CorrelationId = command.CorrelationId,
        ScheduleName = command.ScheduleName,
        ExportType = ExportType.Incremental,
        Result = new ExportResult
        {
          Success = result.Success,
          Results = new[] { result }.ToList()
        },
        Duration = stopwatch.Elapsed,
        StartedAt = startTime,
        ManuallyTriggered = command.ManuallyTriggered,
        TriggeredBy = command.TriggeredBy,
        Metrics = CreateMetrics(result, stopwatch.Elapsed)
      });

      // Success is automatically tracked by Wolverine

      _logger.LogInformation("Incremental export completed successfully for {ScheduleName}: {RecordCount} records in {Duration}ms",
        command.ScheduleName, result.RecordCount, stopwatch.ElapsedMilliseconds);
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
        ExportType = ExportType.Incremental,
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
        Context = new FailureContext
        {
          Stage = "IncrementalExport",
          Component = "EventStreamExporter",
          Operation = "ExportIncremental"
        }
      });

      _logger.LogError(ex, "Incremental export failed for {ScheduleName} after {Duration}ms",
        command.ScheduleName, stopwatch.ElapsedMilliseconds);

      // Re-throw for Wolverine retry handling
      throw;
    }
    finally
    {
      await _executionLock.ReleaseLock(command.ScheduleName, executionId);
    }
  }


  private async Task ScheduleNextOccurrence(RunIncrementalExport command, IMessageContext context)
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

      var nextCommand = new RunIncrementalExport
      {
        ScheduleName = command.ScheduleName,
        FromTimestamp = command.ToTimestamp, // Continue from where we left off
        ToTimestamp = nextOccurrence, // Export up to next scheduled time
        CorrelationId = Guid.NewGuid().ToString()
      };

      await context.ScheduleAsync(nextCommand, nextOccurrence);

      _logger.LogDebug("Scheduled next incremental export for {ScheduleName} at {NextOccurrence}",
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
    // For now, use a simple 1-hour interval for incremental exports
    return DateTimeOffset.UtcNow.AddHours(1);
  }

  private ExportMetrics CreateMetrics(ComponentExportResult result, TimeSpan duration)
  {
    return new ExportMetrics
    {
      TotalRecordsProcessed = result.RecordCount,
      RecordsPerSecond = duration.TotalSeconds > 0 ? result.RecordCount / duration.TotalSeconds : 0,
      FilesWritten = result.FileCount ?? 0,
      DatabaseTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.6), // Estimate
      TransformationTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.3), // Estimate
      WriteTime = TimeSpan.FromMilliseconds(duration.TotalMilliseconds * 0.1) // Estimate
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
    var wrappedException = ExceptionWrapper.WrapException(ex, "incremental-export");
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
    var wrappedException = ExceptionWrapper.WrapException(ex, "incremental-export");
    return wrappedException.IsTransient;
  }
}