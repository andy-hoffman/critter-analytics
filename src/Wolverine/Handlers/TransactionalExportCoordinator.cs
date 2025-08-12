using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Wolverine;
using Marten;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Messages;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Transactional export coordinator that uses Marten's transactional outbox for reliability
/// </summary>
public class TransactionalExportCoordinator
{
  private readonly ILogger<TransactionalExportCoordinator> _logger;

  public TransactionalExportCoordinator(ILogger<TransactionalExportCoordinator> logger)
  {
    _logger = logger;
  }

  /// <summary>
  /// Handle incremental export using transactional outbox pattern
  /// </summary>
  public async Task Handle(
    RunIncrementalExport command, 
    IMessageContext context,
    IDocumentSession session)
  {
    using var activity = new Activity("TransactionalIncrementalExport").Start();
    activity?.SetTag("schedule_name", command.ScheduleName);
    activity?.SetTag("correlation_id", command.CorrelationId);

    _logger.LogInformation("Starting transactional incremental export for {ScheduleName} (Correlation: {CorrelationId})",
      command.ScheduleName, command.CorrelationId);

    try
    {
      // Save checkpoint with initial state
      var checkpoint = new ExportCheckpoint
      {
        ScheduleName = command.ScheduleName,
        Timestamp = command.FromTimestamp,
        EventSequence = command.FromSequence,
        State = "InProgress",
        RecordCounts = new Dictionary<string, long>()
      };
      
      session.Store(checkpoint);

      // Queue component exports using outbox - these will only be sent if the session commits
      await context.SendAsync(new ExportEventStreams
      {
        From = command.FromTimestamp,
        To = command.ToTimestamp,
        FromSequence = command.FromSequence,
        ScheduleName = command.ScheduleName,
        RequestId = command.CorrelationId
      });

      await context.SendAsync(new ExportAggregates
      {
        Date = command.FromTimestamp.Date,
        ScheduleName = command.ScheduleName,
        RequestId = command.CorrelationId
      });

      await context.SendAsync(new ExportTimeSeries
      {
        Date = command.FromTimestamp.Date,
        ScheduleName = command.ScheduleName,
        RequestId = command.CorrelationId
      });

      // Commit the session - this ensures checkpoint is saved AND messages are queued atomically
      await session.SaveChangesAsync();

      _logger.LogInformation("Transactional incremental export queued successfully for {ScheduleName}", 
        command.ScheduleName);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Transactional incremental export failed for {ScheduleName}", 
        command.ScheduleName);
      throw;
    }
  }

  /// <summary>
  /// Handle full export using transactional outbox pattern
  /// </summary>
  public async Task Handle(
    RunFullExport command,
    IMessageContext context, 
    IDocumentSession session)
  {
    using var activity = new Activity("TransactionalFullExport").Start();
    activity?.SetTag("schedule_name", command.ScheduleName);
    activity?.SetTag("correlation_id", command.CorrelationId);

    _logger.LogInformation("Starting transactional full export for {ScheduleName} (Correlation: {CorrelationId})",
      command.ScheduleName, command.CorrelationId);

    try
    {
      // Save checkpoint with initial state  
      var checkpoint = new ExportCheckpoint
      {
        ScheduleName = command.ScheduleName,
        Timestamp = DateTimeOffset.UtcNow,
        EventSequence = 0, // Full exports start from beginning
        State = "InProgress",
        RecordCounts = new Dictionary<string, long>()
      };

      session.Store(checkpoint);

      // Queue component exports using outbox
      await context.SendAsync(new ExportEventStreams
      {
        From = command.FromTimestamp,
        To = command.ToTimestamp,
        FromSequence = 0, // Full export starts from beginning
        ScheduleName = command.ScheduleName,
        RequestId = command.CorrelationId
      });

      await context.SendAsync(new ExportAggregates
      {
        Date = command.FromTimestamp,
        ScheduleName = command.ScheduleName,
        RequestId = command.CorrelationId
      });

      await context.SendAsync(new ExportTimeSeries
      {
        Date = command.FromTimestamp,
        ScheduleName = command.ScheduleName,
        RequestId = command.CorrelationId
      });

      // Commit the session
      await session.SaveChangesAsync();

      _logger.LogInformation("Transactional full export queued successfully for {ScheduleName}",
        command.ScheduleName);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Transactional full export failed for {ScheduleName}",
        command.ScheduleName);
      throw;
    }
  }

  /// <summary>
  /// Handle component export completion and update checkpoint transactionally
  /// </summary>
  public async Task Handle(
    ComponentExportCompleted @event,
    IDocumentSession session)
  {
    using var activity = new Activity("UpdateExportCheckpoint").Start();
    activity?.SetTag("request_id", @event.RequestId);
    activity?.SetTag("component_type", @event.ComponentType);

    _logger.LogInformation("Updating checkpoint for component export completion: {ComponentType} (RequestId: {RequestId})",
      @event.ComponentType, @event.RequestId);

    try
    {
      // Find and update the checkpoint
      var checkpoint = await session.Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == @event.ScheduleName && c.State == "InProgress")
        .OrderByDescending(c => c.Timestamp)
        .FirstOrDefaultAsync();

      if (checkpoint != null)
      {
        // Update the checkpoint with component results
        checkpoint.RecordCounts[@event.ComponentType.ToLower()] = @event.RecordCount;
        checkpoint.EventSequence = Math.Max(checkpoint.EventSequence, @event.LastSequence ?? 0);

        // Check if all components are done (simplified logic - would need better tracking in production)
        var expectedComponents = new[] { "eventstreams", "aggregates", "timeseries" };
        var completedComponents = checkpoint.RecordCounts.Keys.Count;

        if (completedComponents >= expectedComponents.Length)
        {
          checkpoint.State = "Completed";
          checkpoint.Timestamp = DateTimeOffset.UtcNow;
          
          _logger.LogInformation("All components completed for export {ScheduleName}, marking checkpoint as completed",
            @event.ScheduleName);
        }

        session.Store(checkpoint);
        await session.SaveChangesAsync();
      }
      else
      {
        _logger.LogWarning("Could not find in-progress checkpoint for schedule {ScheduleName}",
          @event.ScheduleName);
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to update checkpoint for {ComponentType} completion", @event.ComponentType);
      throw;
    }
  }

  /// <summary>
  /// Handle export failure and mark checkpoint as failed
  /// </summary>
  public async Task Handle(
    HandleExportFailure command,
    IDocumentSession session)
  {
    using var activity = new Activity("HandleExportFailure").Start();
    activity?.SetTag("schedule_name", command.ScheduleName);
    activity?.SetTag("component_type", command.ComponentType);
    activity?.SetTag("request_id", command.RequestId);

    _logger.LogWarning("Handling export failure for {ComponentType} in schedule {ScheduleName}: {ErrorMessage}",
      command.ComponentType, command.ScheduleName, command.ErrorMessage);

    try
    {
      // Find the in-progress checkpoint and mark it as failed
      var checkpoint = await session.Query<ExportCheckpoint>()
        .Where(c => c.ScheduleName == command.ScheduleName && c.State == "InProgress")
        .OrderByDescending(c => c.Timestamp)
        .FirstOrDefaultAsync();

      if (checkpoint != null)
      {
        checkpoint.State = "Failed";
        
        session.Store(checkpoint);
        await session.SaveChangesAsync();

        _logger.LogInformation("Marked checkpoint as failed for schedule {ScheduleName}", command.ScheduleName);
      }
      else
      {
        _logger.LogWarning("Could not find in-progress checkpoint to mark as failed for schedule {ScheduleName}",
          command.ScheduleName);
      }
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to mark export checkpoint as failed for {ScheduleName}", command.ScheduleName);
      throw;
    }
  }
}