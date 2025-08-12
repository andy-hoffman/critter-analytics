namespace Critter.Analytics.Wolverine.Messages;

/// <summary>
/// Command to initialize analytics export schedules
/// </summary>
public class InitializeAnalyticsSchedule
{
  /// <summary>
  /// The configuration name to use for schedules (optional)
  /// </summary>
  public string? ConfigurationName { get; set; }

  /// <summary>
  /// Whether to reset existing schedules
  /// </summary>
  public bool ResetExisting { get; set; } = false;

  /// <summary>
  /// Override schedule definitions (optional)
  /// </summary>
  public Dictionary<string, ScheduleDefinition>? ScheduleOverrides { get; set; }

  /// <summary>
  /// Timestamp when command was created
  /// </summary>
  public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Definition for a scheduled export
/// </summary>
public class ScheduleDefinition
{
  /// <summary>
  /// Name of the schedule
  /// </summary>
  public required string Name { get; set; }

  /// <summary>
  /// Type of export (Full or Incremental)
  /// </summary>
  public required string ExportType { get; set; }

  /// <summary>
  /// Cron expression for scheduling
  /// </summary>
  public required string CronExpression { get; set; }

  /// <summary>
  /// Whether the schedule is enabled
  /// </summary>
  public bool Enabled { get; set; } = true;

  /// <summary>
  /// Maximum number of retries on failure
  /// </summary>
  public int MaxRetries { get; set; } = 3;

  /// <summary>
  /// Timeout for the export operation
  /// </summary>
  public TimeSpan Timeout { get; set; } = TimeSpan.FromHours(2);

  /// <summary>
  /// Additional metadata for the schedule
  /// </summary>
  public Dictionary<string, string> Metadata { get; set; } = new();
}