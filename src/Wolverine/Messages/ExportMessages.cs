using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Wolverine.Messages;

/// <summary>
/// Command to export event streams for a specific time range
/// </summary>
public record ExportEventStreams
{
  public DateTimeOffset From { get; init; }
  public DateTimeOffset To { get; init; }
  public long FromSequence { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public string RequestId { get; init; } = Guid.NewGuid().ToString();
  public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Command to export aggregates for a specific date
/// </summary>
public record ExportAggregates
{
  public DateTimeOffset Date { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public string RequestId { get; init; } = Guid.NewGuid().ToString();
  public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Command to export time series data for a specific date
/// </summary>
public record ExportTimeSeries
{
  public DateTimeOffset Date { get; init; }
  public string ScheduleName { get; init; } = string.Empty;
  public string RequestId { get; init; } = Guid.NewGuid().ToString();
  public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Command to coordinate a full export across all components
/// </summary>
public record RunFullExportCommand
{
  public string ScheduleName { get; init; } = string.Empty;
  public DateTime ExportDate { get; init; }
  public string RequestId { get; init; } = Guid.NewGuid().ToString();
  public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Command to coordinate an incremental export across all components
/// </summary>
public record RunIncrementalExportCommand
{
  public string ScheduleName { get; init; } = string.Empty;
  public DateTimeOffset From { get; init; }
  public DateTimeOffset To { get; init; }
  public long FromSequence { get; init; }
  public string RequestId { get; init; } = Guid.NewGuid().ToString();
  public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Event published when a component export is completed
/// </summary>
public record ComponentExportCompleted
{
  public string ScheduleName { get; init; } = string.Empty;
  public string ComponentType { get; init; } = string.Empty;
  public long RecordCount { get; init; }
  public long? LastSequence { get; init; }
  public bool Success { get; init; }
  public string? ErrorMessage { get; init; }
  public TimeSpan Duration { get; init; }
  public string RequestId { get; init; } = string.Empty;
  public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Command to handle export checkpoint failures and rollback
/// </summary>
public record HandleExportFailure
{
  public string ScheduleName { get; init; } = string.Empty;
  public string RequestId { get; init; } = string.Empty;
  public string ComponentType { get; init; } = string.Empty;
  public string ErrorMessage { get; init; } = string.Empty;
  public DateTimeOffset FailedAt { get; init; } = DateTimeOffset.UtcNow;
}

// Note: ExportCompleted is defined in /src/Wolverine/Messages/ExportCompleted.cs