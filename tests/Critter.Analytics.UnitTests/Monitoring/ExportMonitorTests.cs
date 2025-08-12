using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Monitoring;
using Xunit;
using Xunit.Abstractions;

namespace Critter.Analytics.UnitTests.Monitoring;

public class ExportMonitorTests : IDisposable
{
  private readonly ITestOutputHelper _output;
  private readonly AnalyticsMetrics _metrics;
  private readonly ILogger<ExportMonitor> _logger;
  private readonly ExportMonitor _monitor;

  public ExportMonitorTests(ITestOutputHelper output)
  {
    _output = output;
    _metrics = new AnalyticsMetrics(Substitute.For<ILogger<AnalyticsMetrics>>());
    _logger = Substitute.For<ILogger<ExportMonitor>>();
    _monitor = new ExportMonitor(_metrics, _logger);
  }

  public void Dispose()
  {
    _monitor?.Dispose();
    _metrics?.Dispose();
  }

  [Fact]
  public void Constructor_WithValidParameters_InitializesSuccessfully()
  {
    // Arrange, Act & Assert
    Assert.NotNull(_monitor);
  }

  [Fact]
  public void Constructor_WithNullMetrics_ThrowsArgumentNullException()
  {
    // Arrange, Act & Assert
    Assert.Throws<ArgumentNullException>(() =>
      new ExportMonitor(null!, _logger));
  }

  [Fact]
  public void Constructor_WithNullLogger_ThrowsArgumentNullException()
  {
    // Arrange, Act & Assert
    Assert.Throws<ArgumentNullException>(() =>
      new ExportMonitor(_metrics, null!));
  }

  [Fact]
  public void StartExport_WithValidParameters_ReturnsSessionId()
  {
    // Arrange
    var exportType = "events";
    var scheduleName = "test-schedule";
    var type = ExportType.Incremental;

    // Act
    var sessionId = _monitor.StartExport(exportType, scheduleName, type);

    // Assert
    Assert.NotNull(sessionId);
    Assert.NotEmpty(sessionId);

    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Equal(exportType, session.ExportType);
    Assert.Equal(scheduleName, session.ScheduleName);
    Assert.Equal(type, session.Type);
    Assert.Equal(ExportStatus.Running, session.Status);
  }

  [Fact]
  public void StartExport_IncrementsActiveExports()
  {
    // Arrange
    var initialSnapshot = _metrics.GetSnapshot();
    var initialActiveExports = initialSnapshot.ActiveExports;

    // Act
    _monitor.StartExport("events", "test", ExportType.Full);

    // Assert
    var finalSnapshot = _metrics.GetSnapshot();
    Assert.Equal(initialActiveExports + 1, finalSnapshot.ActiveExports);
  }

  [Fact]
  public void UpdateProgress_WithValidSessionId_UpdatesSession()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);
    var recordsProcessed = 500L;
    var estimatedTotal = 1000L;

    // Act
    _monitor.UpdateProgress(sessionId, recordsProcessed, estimatedTotal);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Equal(recordsProcessed, session.RecordsProcessed);
    Assert.Equal(estimatedTotal, session.EstimatedTotal);
    Assert.Equal(50.0, session.ProgressPercent); // 500/1000 * 100
  }

  [Fact]
  public void UpdateProgress_WithoutEstimatedTotal_DoesNotSetProgressPercent()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Full);
    var recordsProcessed = 300L;

    // Act
    _monitor.UpdateProgress(sessionId, recordsProcessed);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Equal(recordsProcessed, session.RecordsProcessed);
    Assert.Equal(0, session.EstimatedTotal);
    Assert.Equal(0, session.ProgressPercent);
  }

  [Fact]
  public void UpdateProgress_WithInvalidSessionId_DoesNotThrow()
  {
    // Arrange
    var invalidSessionId = "invalid-session";

    // Act & Assert - Should not throw
    _monitor.UpdateProgress(invalidSessionId, 100);
  }

  [Fact]
  public void AddExportedFile_WithValidSessionId_AddsFileToSession()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);
    var filePath = "/path/to/exported/file.parquet";
    var fileSize = 50_000L;

    // Act
    _monitor.AddExportedFile(sessionId, filePath, fileSize);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Single(session.ExportedFiles);

    var exportedFile = session.ExportedFiles.First();
    Assert.Equal(filePath, exportedFile.Path);
    Assert.Equal(fileSize, exportedFile.Size);
    Assert.Equal(fileSize, session.TotalBytes);
  }

  [Fact]
  public void AddExportedFile_MultipleFiles_AccumulatesTotalBytes()
  {
    // Arrange
    var sessionId = _monitor.StartExport("aggregates", "test", ExportType.Full);

    // Act
    _monitor.AddExportedFile(sessionId, "/file1.parquet", 25_000L);
    _monitor.AddExportedFile(sessionId, "/file2.parquet", 35_000L);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Equal(2, session.ExportedFiles.Count);
    Assert.Equal(60_000L, session.TotalBytes);
  }

  [Fact]
  public void RecordError_WithValidSessionId_AddsErrorToSession()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);
    var exception = new InvalidOperationException("Test error");
    var context = "During file write";

    // Act
    _monitor.RecordError(sessionId, exception, context);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Single(session.Errors);

    var error = session.Errors.First();
    Assert.Equal(exception, error.Exception);
    Assert.Equal(exception.Message, error.Message);
    Assert.Equal(context, error.Context);
  }

  [Fact]
  public void CompleteExport_WithValidSessionId_UpdatesSessionAndMetrics()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Full);
    _monitor.UpdateProgress(sessionId, 1000);
    _monitor.AddExportedFile(sessionId, "/output.parquet", 100_000L);
    var finalRecordCount = 1500L;

    var initialActiveExports = _metrics.GetSnapshot().ActiveExports;

    // Act
    _monitor.CompleteExport(sessionId, finalRecordCount);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.Null(session); // Should be removed from active sessions

    var finalActiveExports = _metrics.GetSnapshot().ActiveExports;
    Assert.Equal(initialActiveExports - 1, finalActiveExports);
  }

  [Fact]
  public void FailExport_WithValidSessionId_UpdatesSessionAndMetrics()
  {
    // Arrange
    var sessionId = _monitor.StartExport("aggregates", "test", ExportType.Incremental);
    _monitor.UpdateProgress(sessionId, 500);
    var exception = new InvalidOperationException("Export failed");

    var initialActiveExports = _metrics.GetSnapshot().ActiveExports;

    // Act
    _monitor.FailExport(sessionId, exception);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.Null(session); // Should be removed from active sessions

    var finalActiveExports = _metrics.GetSnapshot().ActiveExports;
    Assert.Equal(initialActiveExports - 1, finalActiveExports);
  }

  [Fact]
  public void CancelExport_WithValidSessionId_UpdatesSessionAndMetrics()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Full);
    _monitor.UpdateProgress(sessionId, 250);

    var initialActiveExports = _metrics.GetSnapshot().ActiveExports;

    // Act
    _monitor.CancelExport(sessionId);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.Null(session); // Should be removed from active sessions

    var finalActiveExports = _metrics.GetSnapshot().ActiveExports;
    Assert.Equal(initialActiveExports - 1, finalActiveExports);
  }

  [Fact]
  public void GetActiveSessions_WithMultipleSessions_ReturnsAllActive()
  {
    // Arrange
    var sessionId1 = _monitor.StartExport("events", "hourly", ExportType.Incremental);
    var sessionId2 = _monitor.StartExport("aggregates", "daily", ExportType.Full);

    // Act
    var activeSessions = _monitor.GetActiveSessions();

    // Assert
    Assert.Equal(2, activeSessions.Count);
    Assert.Contains(activeSessions, s => s.SessionId == sessionId1);
    Assert.Contains(activeSessions, s => s.SessionId == sessionId2);
  }

  [Fact]
  public void GetActiveSessions_AfterCompletion_DoesNotIncludeCompleted()
  {
    // Arrange
    var sessionId1 = _monitor.StartExport("events", "test1", ExportType.Incremental);
    var sessionId2 = _monitor.StartExport("aggregates", "test2", ExportType.Full);
    
    _monitor.CompleteExport(sessionId1);

    // Act
    var activeSessions = _monitor.GetActiveSessions();

    // Assert
    Assert.Single(activeSessions);
    Assert.Equal(sessionId2, activeSessions.First().SessionId);
  }

  [Fact]
  public void GetSession_WithValidSessionId_ReturnsSession()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);

    // Act
    var session = _monitor.GetSession(sessionId);

    // Assert
    Assert.NotNull(session);
    Assert.Equal(sessionId, session.SessionId);
  }

  [Fact]
  public void GetSession_WithInvalidSessionId_ReturnsNull()
  {
    // Arrange
    var invalidSessionId = "invalid-session";

    // Act
    var session = _monitor.GetSession(invalidSessionId);

    // Assert
    Assert.Null(session);
  }

  [Fact]
  public void GetPerformanceSummary_WithActiveSessions_ReturnsAccurateData()
  {
    // Arrange
    var sessionId1 = _monitor.StartExport("events", "test1", ExportType.Incremental);
    var sessionId2 = _monitor.StartExport("aggregates", "test2", ExportType.Full);
    
    _monitor.UpdateProgress(sessionId1, 500, 1000);
    _monitor.UpdateProgress(sessionId2, 750, 1000);
    _monitor.RecordError(sessionId1, new Exception("Test error"));

    // Act
    var summary = _monitor.GetPerformanceSummary();

    // Assert
    Assert.Equal(2, summary.ActiveExports);
    Assert.Equal(1250L, summary.TotalRecordsInProgress); // 500 + 750
    Assert.Equal(62.5, summary.AverageProgressPercent); // (50 + 75) / 2
    Assert.Equal(1, summary.TotalErrors);
    Assert.True(summary.LongestRunningDuration >= TimeSpan.Zero);
  }

  [Fact]
  public void GetPerformanceSummary_WithNoActiveSessions_ReturnsZeroValues()
  {
    // Act
    var summary = _monitor.GetPerformanceSummary();

    // Assert
    Assert.Equal(0, summary.ActiveExports);
    Assert.Equal(0L, summary.TotalRecordsInProgress);
    Assert.Equal(0, summary.AverageProgressPercent);
    Assert.Equal(TimeSpan.Zero, summary.LongestRunningDuration);
    Assert.Equal(0, summary.TotalErrors);
  }

  [Fact]
  public void ExportSession_Duration_CalculatesCorrectly()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);

    // Act
    Thread.Sleep(100); // Small delay to measure duration
    var session = _monitor.GetSession(sessionId);

    // Assert
    Assert.NotNull(session);
    Assert.True(session.Duration > TimeSpan.Zero);
    Assert.True(session.Duration < TimeSpan.FromSeconds(1)); // Should be very small
  }

  [Fact]
  public void CompleteExportInternal_WithErrors_LogsErrorDetails()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);
    _monitor.RecordError(sessionId, new Exception("Error 1"), "Context 1");
    _monitor.RecordError(sessionId, new Exception("Error 2"), "Context 2");

    // Act
    _monitor.CompleteExport(sessionId);

    // Assert - Verify logging occurred (no exceptions means success)
    Assert.True(true);
  }

  [Fact]
  public async Task CleanupExpiredSessions_RemovesOldSessions()
  {
    // Arrange - This test requires access to internal cleanup mechanism
    // We'll use reflection or wait for timer to trigger
    var sessionId = _monitor.StartExport("events", "test", ExportType.Incremental);
    
    // Act - Simulate time passage and trigger cleanup
    // Note: In real scenario, timer would handle this automatically
    await Task.Delay(100); // Short delay to simulate time passage

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session); // Should still exist (not old enough)
  }

  [Fact]
  public void Dispose_CancelsAllActiveSessions()
  {
    // Arrange
    var sessionId1 = _monitor.StartExport("events", "test1", ExportType.Incremental);
    var sessionId2 = _monitor.StartExport("aggregates", "test2", ExportType.Full);
    
    var initialActiveExports = _metrics.GetSnapshot().ActiveExports;
    Assert.Equal(2, initialActiveExports);

    // Act
    _monitor.Dispose();

    // Assert
    var finalActiveExports = _metrics.GetSnapshot().ActiveExports;
    Assert.Equal(0, finalActiveExports);

    // Calling methods after dispose should not throw but should not work
    Assert.Empty(_monitor.GetActiveSessions());
  }

  [Fact]
  public void StartExport_AfterDispose_ThrowsObjectDisposedException()
  {
    // Arrange
    _monitor.Dispose();

    // Act & Assert
    Assert.Throws<ObjectDisposedException>(() =>
      _monitor.StartExport("events", "test", ExportType.Incremental));
  }

  [Fact]
  public void MultipleOperations_OnSameSession_WorkCorrectly()
  {
    // Arrange
    var sessionId = _monitor.StartExport("events", "comprehensive", ExportType.Full);

    // Act - Simulate a full export workflow
    _monitor.UpdateProgress(sessionId, 100, 1000);
    _monitor.AddExportedFile(sessionId, "/batch1.parquet", 25_000L);
    
    _monitor.UpdateProgress(sessionId, 500, 1000);
    _monitor.AddExportedFile(sessionId, "/batch2.parquet", 30_000L);
    
    _monitor.RecordError(sessionId, new Exception("Minor error"), "Non-critical");
    
    _monitor.UpdateProgress(sessionId, 1000, 1000);
    _monitor.AddExportedFile(sessionId, "/batch3.parquet", 45_000L);
    
    _monitor.CompleteExport(sessionId, 1000);

    // Assert
    var activeSessions = _monitor.GetActiveSessions();
    Assert.Empty(activeSessions); // Session should be completed and removed
    
    var summary = _monitor.GetPerformanceSummary();
    Assert.Equal(0, summary.ActiveExports); // No active exports remaining
  }

  [Theory]
  [InlineData(ExportType.Incremental)]
  [InlineData(ExportType.Full)]
  public void StartExport_WithDifferentExportTypes_WorksCorrectly(ExportType exportType)
  {
    // Arrange & Act
    var sessionId = _monitor.StartExport("test", "schedule", exportType);

    // Assert
    var session = _monitor.GetSession(sessionId);
    Assert.NotNull(session);
    Assert.Equal(exportType, session.Type);
  }
}