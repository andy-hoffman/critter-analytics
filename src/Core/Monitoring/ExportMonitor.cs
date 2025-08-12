using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Diagnostics;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Tracks export progress and performance metrics
/// </summary>
public class ExportMonitor : IDisposable
{
  private readonly AnalyticsMetrics _metrics;
  private readonly ILogger<ExportMonitor> _logger;
  private readonly ConcurrentDictionary<string, ExportSession> _activeSessions = new();
  private readonly Timer _cleanupTimer;
  private volatile bool _disposed;
  
  public ExportMonitor(AnalyticsMetrics metrics, ILogger<ExportMonitor> logger)
  {
    _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    
    // Cleanup expired sessions every minute
    _cleanupTimer = new Timer(CleanupExpiredSessions, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    
    _logger.LogInformation("Export monitor initialized");
  }
  
  /// <summary>
  /// Start monitoring an export operation
  /// </summary>
  public string StartExport(string exportType, string scheduleName, ExportType type)
  {
    if (_disposed)
      throw new ObjectDisposedException(nameof(ExportMonitor));
    
    var sessionId = Guid.NewGuid().ToString("N");
    var session = new ExportSession
    {
      SessionId = sessionId,
      ExportType = exportType,
      ScheduleName = scheduleName,
      Type = type,
      StartTime = DateTime.UtcNow,
      Status = ExportStatus.Running,
      Stopwatch = Stopwatch.StartNew()
    };
    
    if (_activeSessions.TryAdd(sessionId, session))
    {
      _metrics.IncrementActiveExports();
      
      _logger.LogInformation(
        "Started export session {SessionId}: {ExportType} for schedule {ScheduleName}",
        sessionId, exportType, scheduleName);
      
      return sessionId;
    }
    
    throw new InvalidOperationException($"Failed to start export session {sessionId}");
  }
  
  /// <summary>
  /// Update export progress
  /// </summary>
  public void UpdateProgress(string sessionId, long recordsProcessed, long estimatedTotal = 0)
  {
    if (_disposed || !_activeSessions.TryGetValue(sessionId, out var session))
      return;
    
    session.RecordsProcessed = recordsProcessed;
    session.EstimatedTotal = estimatedTotal;
    session.LastUpdateTime = DateTime.UtcNow;
    
    if (estimatedTotal > 0)
    {
      session.ProgressPercent = (recordsProcessed / (double)estimatedTotal) * 100;
    }
    
    _logger.LogDebug(
      "Export progress {SessionId}: {RecordsProcessed}/{EstimatedTotal} ({ProgressPercent:F1}%)",
      sessionId, recordsProcessed, estimatedTotal, session.ProgressPercent);
  }
  
  /// <summary>
  /// Add a file to the export session
  /// </summary>
  public void AddExportedFile(string sessionId, string filePath, long fileSize)
  {
    if (_disposed || !_activeSessions.TryGetValue(sessionId, out var session))
      return;
    
    session.ExportedFiles.Add(new ExportedFile
    {
      Path = filePath,
      Size = fileSize,
      Timestamp = DateTime.UtcNow
    });
    
    session.TotalBytes += fileSize;
    
    _logger.LogDebug(
      "Added file to export {SessionId}: {FilePath} ({FileSize} bytes)",
      sessionId, filePath, fileSize);
  }
  
  /// <summary>
  /// Record an error during export
  /// </summary>
  public void RecordError(string sessionId, Exception exception, string? context = null)
  {
    if (_disposed || !_activeSessions.TryGetValue(sessionId, out var session))
      return;
    
    var error = new ExportError
    {
      Exception = exception,
      Message = exception.Message,
      Context = context,
      Timestamp = DateTime.UtcNow
    };
    
    session.Errors.Add(error);
    
    _logger.LogWarning(exception,
      "Export error in session {SessionId}: {ErrorMessage} (Context: {Context})",
      sessionId, exception.Message, context);
  }
  
  /// <summary>
  /// Complete an export session successfully
  /// </summary>
  public void CompleteExport(string sessionId, long finalRecordCount = 0)
  {
    CompleteExportInternal(sessionId, ExportStatus.Completed, finalRecordCount);
  }
  
  /// <summary>
  /// Mark an export session as failed
  /// </summary>
  public void FailExport(string sessionId, Exception? exception = null)
  {
    if (exception != null)
    {
      RecordError(sessionId, exception, "Export failed");
    }
    
    CompleteExportInternal(sessionId, ExportStatus.Failed);
  }
  
  /// <summary>
  /// Cancel an export session
  /// </summary>
  public void CancelExport(string sessionId)
  {
    CompleteExportInternal(sessionId, ExportStatus.Cancelled);
  }
  
  private void CompleteExportInternal(string sessionId, ExportStatus status, long finalRecordCount = 0)
  {
    if (_disposed || !_activeSessions.TryRemove(sessionId, out var session))
      return;
    
    session.Status = status;
    session.EndTime = DateTime.UtcNow;
    session.Stopwatch.Stop();
    
    if (finalRecordCount > 0)
    {
      session.RecordsProcessed = finalRecordCount;
    }
    
    _metrics.DecrementActiveExports();
    
    // Record comprehensive export metrics
    var tags = new Dictionary<string, object>
    {
      ["export_type"] = session.ExportType,
      ["schedule_name"] = session.ScheduleName,
      ["export_mode"] = session.Type.ToString(),
      ["session_id"] = sessionId
    };
    
    _metrics.RecordExportOperation(
      session.ExportType,
      session.Stopwatch.Elapsed,
      session.RecordsProcessed,
      session.TotalBytes,
      status == ExportStatus.Completed,
      tags);
    
    // Record file metrics
    foreach (var file in session.ExportedFiles)
    {
      _metrics.RecordExportOperation(
        $"{session.ExportType}_file",
        TimeSpan.Zero, // File-level duration not tracked separately
        0,
        file.Size,
        true,
        new Dictionary<string, object>(tags)
        {
          ["file_path"] = file.Path
        });
    }
    
    // Record events exported
    if (session.RecordsProcessed > 0)
    {
      _metrics.RecordEventsExported(session.RecordsProcessed, tags);
    }
    
    _logger.LogInformation(
      "Export session {SessionId} {Status}: {ExportType} processed {RecordsProcessed} records in {Duration}ms, {FileCount} files ({TotalBytes} bytes), {ErrorCount} errors",
      sessionId, status, session.ExportType, session.RecordsProcessed, 
      session.Stopwatch.ElapsedMilliseconds, session.ExportedFiles.Count, 
      session.TotalBytes, session.Errors.Count);
    
    // Log errors if any
    if (session.Errors.Any())
    {
      _logger.LogWarning(
        "Export session {SessionId} completed with {ErrorCount} errors",
        sessionId, session.Errors.Count);
      
      foreach (var error in session.Errors.Take(5)) // Log first 5 errors
      {
        _logger.LogWarning(
          "Export error: {ErrorMessage} at {Timestamp} (Context: {Context})",
          error.Message, error.Timestamp, error.Context);
      }
    }
  }
  
  /// <summary>
  /// Get current export sessions
  /// </summary>
  public IReadOnlyCollection<ExportSession> GetActiveSessions()
  {
    if (_disposed)
      return Array.Empty<ExportSession>();
    
    return _activeSessions.Values.ToList().AsReadOnly();
  }
  
  /// <summary>
  /// Get session by ID
  /// </summary>
  public ExportSession? GetSession(string sessionId)
  {
    if (_disposed)
      return null;
    
    _activeSessions.TryGetValue(sessionId, out var session);
    return session;
  }
  
  /// <summary>
  /// Get export performance summary
  /// </summary>
  public ExportPerformanceSummary GetPerformanceSummary()
  {
    if (_disposed)
      return new ExportPerformanceSummary();
    
    var activeSessions = _activeSessions.Values.ToList();
    
    return new ExportPerformanceSummary
    {
      ActiveExports = activeSessions.Count,
      TotalRecordsInProgress = activeSessions.Sum(s => s.RecordsProcessed),
      AverageProgressPercent = activeSessions.Any() 
        ? activeSessions.Average(s => s.ProgressPercent)
        : 0,
      LongestRunningDuration = activeSessions.Any() 
        ? activeSessions.Max(s => DateTime.UtcNow - s.StartTime)
        : TimeSpan.Zero,
      TotalErrors = activeSessions.Sum(s => s.Errors.Count),
      Timestamp = DateTime.UtcNow
    };
  }
  
  private void CleanupExpiredSessions(object? state)
  {
    if (_disposed)
      return;
    
    var expiredThreshold = DateTime.UtcNow.AddHours(-6); // Clean up sessions older than 6 hours
    var expiredSessions = _activeSessions.Values
      .Where(s => s.StartTime < expiredThreshold)
      .ToList();
    
    foreach (var session in expiredSessions)
    {
      if (_activeSessions.TryRemove(session.SessionId, out _))
      {
        _logger.LogWarning(
          "Cleaned up expired export session {SessionId} that started at {StartTime}",
          session.SessionId, session.StartTime);
        
        // Treat as failed since it didn't complete normally
        _metrics.DecrementActiveExports();
      }
    }
    
    if (expiredSessions.Any())
    {
      _logger.LogInformation("Cleaned up {ExpiredCount} expired export sessions", expiredSessions.Count);
    }
  }
  
  public void Dispose()
  {
    if (!_disposed)
    {
      _disposed = true;
      _cleanupTimer?.Dispose();
      
      // Complete any remaining active sessions as cancelled
      foreach (var session in _activeSessions.Values)
      {
        session.Status = ExportStatus.Cancelled;
        session.EndTime = DateTime.UtcNow;
        session.Stopwatch.Stop();
        _metrics.DecrementActiveExports();
      }
      
      _activeSessions.Clear();
      _logger.LogInformation("Export monitor disposed");
    }
  }
}

/// <summary>
/// Represents an active export session
/// </summary>
public class ExportSession
{
  public string SessionId { get; set; } = string.Empty;
  public string ExportType { get; set; } = string.Empty;
  public string ScheduleName { get; set; } = string.Empty;
  public ExportType Type { get; set; }
  public DateTime StartTime { get; set; }
  public DateTime? EndTime { get; set; }
  public DateTime LastUpdateTime { get; set; }
  public ExportStatus Status { get; set; }
  public Stopwatch Stopwatch { get; set; } = new();
  
  public long RecordsProcessed { get; set; }
  public long EstimatedTotal { get; set; }
  public double ProgressPercent { get; set; }
  public long TotalBytes { get; set; }
  
  public List<ExportedFile> ExportedFiles { get; set; } = new();
  public List<ExportError> Errors { get; set; } = new();
  
  public TimeSpan Duration => Status == ExportStatus.Running 
    ? DateTime.UtcNow - StartTime 
    : (EndTime ?? DateTime.UtcNow) - StartTime;
}

/// <summary>
/// Represents an exported file
/// </summary>
public class ExportedFile
{
  public string Path { get; set; } = string.Empty;
  public long Size { get; set; }
  public DateTime Timestamp { get; set; }
}

/// <summary>
/// Represents an export error
/// </summary>
public class ExportError
{
  public Exception Exception { get; set; } = new InvalidOperationException();
  public string Message { get; set; } = string.Empty;
  public string? Context { get; set; }
  public DateTime Timestamp { get; set; }
}

/// <summary>
/// Export session status
/// </summary>
public enum ExportStatus
{
  Running,
  Completed,
  Failed,
  Cancelled
}

/// <summary>
/// Performance summary for exports
/// </summary>
public class ExportPerformanceSummary
{
  public int ActiveExports { get; set; }
  public long TotalRecordsInProgress { get; set; }
  public double AverageProgressPercent { get; set; }
  public TimeSpan LongestRunningDuration { get; set; }
  public int TotalErrors { get; set; }
  public DateTime Timestamp { get; set; }
}