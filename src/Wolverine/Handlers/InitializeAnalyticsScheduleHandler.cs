using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCrontab;
using Wolverine;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Wolverine.Messages;

namespace Critter.Analytics.Wolverine.Handlers;

/// <summary>
/// Handler for initializing analytics export schedules
/// </summary>
public class InitializeAnalyticsScheduleHandler
{
  private readonly IMessageBus _messageBus;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<InitializeAnalyticsScheduleHandler> _logger;
  private readonly ScheduleTrackingService _scheduleTracker;

  public InitializeAnalyticsScheduleHandler(
    IMessageBus messageBus,
    IOptions<AnalyticsOptions> options,
    ILogger<InitializeAnalyticsScheduleHandler> logger,
    ScheduleTrackingService scheduleTracker)
  {
    _messageBus = messageBus;
    _options = options.Value;
    _logger = logger;
    _scheduleTracker = scheduleTracker;
  }

  /// <summary>
  /// Handle schedule initialization command
  /// </summary>
  public async Task Handle(InitializeAnalyticsSchedule command, IMessageContext context)
  {
    _logger.LogInformation("Initializing analytics export schedules - Configuration: {ConfigurationName}, Reset: {ResetExisting}",
      command.ConfigurationName, command.ResetExisting);

    try
    {
      if (command.ResetExisting)
      {
        await _scheduleTracker.ClearAllSchedules();
        _logger.LogInformation("Cleared existing schedules");
      }

      var schedulesToCreate = GetSchedulesToCreate(command);
      var scheduledCount = 0;

      foreach (var schedule in schedulesToCreate)
      {
        if (!schedule.Enabled)
        {
          _logger.LogDebug("Skipping disabled schedule: {ScheduleName}", schedule.Name);
          continue;
        }

        await CreateSchedule(schedule, context);
        scheduledCount++;
      }

      await _scheduleTracker.MarkInitializationComplete();

      _logger.LogInformation("Successfully initialized {ScheduledCount} analytics schedules", scheduledCount);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to initialize analytics schedules");
      throw;
    }
  }

  private List<ScheduleDefinition> GetSchedulesToCreate(InitializeAnalyticsSchedule command)
  {
    // Use override schedules if provided, otherwise use configuration
    if (command.ScheduleOverrides?.Any() == true)
    {
      return command.ScheduleOverrides.Values.ToList();
    }

    // Convert from AnalyticsOptions to ScheduleDefinitions
    return _options.Schedules.Select(s => new ScheduleDefinition
    {
      Name = s.Name,
      ExportType = s.Type.ToString(),
      CronExpression = ConvertToCronExpression(s),
      Enabled = true,
      MaxRetries = 3,
      Timeout = TimeSpan.FromHours(2),
      Metadata = new Dictionary<string, string>
      {
        { "IncludeEventStreams", s.IncludeEventStreams.ToString() },
        { "IncludeAggregates", s.IncludeAggregates.ToString() },
        { "IncludeTimeSeries", s.IncludeTimeSeries.ToString() },
        { "LookbackWindow", s.LookbackWindow.ToString() }
      }
    }).ToList();
  }

  private async Task CreateSchedule(ScheduleDefinition schedule, IMessageContext context)
  {
    try
    {
      // Validate cron expression
      var cronSchedule = CrontabSchedule.Parse(schedule.CronExpression);
      var nextOccurrence = cronSchedule.GetNextOccurrence(DateTime.UtcNow);

      _logger.LogDebug("Creating schedule {ScheduleName} ({ExportType}) - Next run: {NextOccurrence}",
        schedule.Name, schedule.ExportType, nextOccurrence);

      // Track this schedule
      await _scheduleTracker.RegisterSchedule(schedule);

      // Schedule the first occurrence
      var message = CreateExportCommand(schedule);
      
      await context.ScheduleAsync(message, nextOccurrence);

      _logger.LogInformation("Scheduled {ExportType} export '{ScheduleName}' for {NextOccurrence}",
        schedule.ExportType, schedule.Name, nextOccurrence);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to create schedule {ScheduleName}", schedule.Name);
      throw;
    }
  }

  private object CreateExportCommand(ScheduleDefinition schedule)
  {
    var correlationId = Guid.NewGuid().ToString();
    var now = DateTimeOffset.UtcNow;

    return schedule.ExportType.ToUpperInvariant() switch
    {
      "FULL" => new RunFullExport
      {
        ScheduleName = schedule.Name,
        FromTimestamp = GetFromTimestamp(schedule, now),
        ToTimestamp = now,
        CorrelationId = correlationId,
        Timeout = schedule.Timeout
      },
      "INCREMENTAL" => new RunIncrementalExport
      {
        ScheduleName = schedule.Name,
        FromTimestamp = GetFromTimestamp(schedule, now),
        ToTimestamp = now,
        CorrelationId = correlationId,
        Timeout = schedule.Timeout
      },
      _ => throw new ArgumentException($"Unknown export type: {schedule.ExportType}")
    };
  }

  private DateTimeOffset GetFromTimestamp(ScheduleDefinition schedule, DateTimeOffset to)
  {
    // Extract lookback from metadata or use default
    if (schedule.Metadata.TryGetValue("LookbackWindow", out var lookbackStr) &&
        TimeSpan.TryParse(lookbackStr, out var lookback))
    {
      return to - lookback;
    }

    // Default lookback based on export type
    return schedule.ExportType.ToUpperInvariant() switch
    {
      "FULL" => to.Date, // Start of day for full exports
      "INCREMENTAL" => to.AddHours(-1), // 1 hour for incremental
      _ => to.AddHours(-1)
    };
  }

  private string ConvertToCronExpression(ExportSchedule schedule)
  {
    // Convert ExportSchedule to cron expression
    if (!string.IsNullOrEmpty(schedule.CronExpression))
    {
      return schedule.CronExpression;
    }

    if (schedule.Interval.HasValue)
    {
      // Convert interval to cron expression
      var minutes = (int)schedule.Interval.Value.TotalMinutes;
      return $"*/{minutes} * * * *"; // Every N minutes
    }

    if (schedule.DailyAt.HasValue)
    {
      var time = schedule.DailyAt.Value;
      return $"{time.Minute} {time.Hour} * * *"; // Daily at specific time
    }

    if (schedule.WeeklyOn.HasValue)
    {
      var dayOfWeek = (int)schedule.WeeklyOn.Value;
      var time = schedule.DailyAt ?? new TimeOnly(2, 0); // Default 2 AM
      return $"{time.Minute} {time.Hour} * * {dayOfWeek}"; // Weekly on specific day
    }

    if (schedule.MonthlyOnDay.HasValue)
    {
      var time = schedule.DailyAt ?? new TimeOnly(2, 0); // Default 2 AM
      return $"{time.Minute} {time.Hour} {schedule.MonthlyOnDay.Value} * *"; // Monthly on specific day
    }

    // Default: every hour
    return "0 * * * *";
  }
}

/// <summary>
/// Service for tracking active schedules and preventing duplicates
/// </summary>
public class ScheduleTrackingService
{
  private readonly ILogger<ScheduleTrackingService> _logger;
  private readonly Dictionary<string, ScheduleDefinition> _activeSchedules = new();
  private readonly object _lock = new object();

  public ScheduleTrackingService(ILogger<ScheduleTrackingService> logger)
  {
    _logger = logger;
  }

  public Task RegisterSchedule(ScheduleDefinition schedule)
  {
    lock (_lock)
    {
      if (_activeSchedules.ContainsKey(schedule.Name))
      {
        _logger.LogWarning("Schedule {ScheduleName} already exists, replacing", schedule.Name);
      }

      _activeSchedules[schedule.Name] = schedule;
      _logger.LogDebug("Registered schedule {ScheduleName}", schedule.Name);
    }

    return Task.CompletedTask;
  }

  public Task<bool> IsScheduleActive(string scheduleName)
  {
    lock (_lock)
    {
      return Task.FromResult(_activeSchedules.ContainsKey(scheduleName));
    }
  }

  public Task<ScheduleDefinition?> GetSchedule(string scheduleName)
  {
    lock (_lock)
    {
      return Task.FromResult(_activeSchedules.TryGetValue(scheduleName, out var schedule) ? schedule : null);
    }
  }

  public Task ClearAllSchedules()
  {
    lock (_lock)
    {
      var count = _activeSchedules.Count;
      _activeSchedules.Clear();
      _logger.LogInformation("Cleared {Count} active schedules", count);
    }

    return Task.CompletedTask;
  }

  public Task MarkInitializationComplete()
  {
    lock (_lock)
    {
      _logger.LogInformation("Schedule initialization completed with {Count} active schedules",
        _activeSchedules.Count);
    }

    return Task.CompletedTask;
  }
}