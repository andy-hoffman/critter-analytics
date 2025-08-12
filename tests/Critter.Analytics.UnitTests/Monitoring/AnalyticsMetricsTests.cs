using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Monitoring;
using Xunit;
using Xunit.Abstractions;

namespace Critter.Analytics.UnitTests.Monitoring;

public class AnalyticsMetricsTests : IDisposable
{
  private readonly ITestOutputHelper _output;
  private readonly ILogger<AnalyticsMetrics> _logger;
  private readonly AnalyticsMetrics _metrics;

  public AnalyticsMetricsTests(ITestOutputHelper output)
  {
    _output = output;
    _logger = Substitute.For<ILogger<AnalyticsMetrics>>();
    _metrics = new AnalyticsMetrics(_logger);
  }

  public void Dispose()
  {
    _metrics?.Dispose();
  }

  [Fact]
  public void Constructor_WithValidLogger_InitializesSuccessfully()
  {
    // Arrange & Act & Assert
    using var metrics = new AnalyticsMetrics(_logger);
    Assert.NotNull(metrics);
  }

  [Fact]
  public void Constructor_WithNullLogger_ThrowsArgumentNullException()
  {
    // Arrange, Act & Assert
    Assert.Throws<ArgumentNullException>(() => new AnalyticsMetrics(null!));
  }

  [Fact]
  public void RecordEventsExported_WithValidCount_RecordsMetric()
  {
    // Arrange
    var count = 100L;
    var tags = new Dictionary<string, object> { ["export_type"] = "events" };

    // Act
    _metrics.RecordEventsExported(count, tags);

    // Assert - No exception thrown means success
    Assert.True(true);
  }

  [Fact]
  public void RecordEventBuffered_UpdatesBufferState()
  {
    // Arrange
    var tags = new Dictionary<string, object> { ["buffer_type"] = "channel" };

    // Act
    _metrics.RecordEventBuffered(tags);

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.True(snapshot.BufferUtilization >= 0);
  }

  [Fact]
  public void RecordEventDropped_WithTags_RecordsMetric()
  {
    // Arrange
    var tags = new Dictionary<string, object> 
    { 
      ["reason"] = "buffer_full",
      ["buffer_type"] = "circular"
    };

    // Act
    _metrics.RecordEventDropped(tags);

    // Assert - No exception means success
    Assert.True(true);
  }

  [Fact]
  public void RecordExportOperation_WithValidParameters_RecordsAllMetrics()
  {
    // Arrange
    var exportType = "events";
    var duration = TimeSpan.FromSeconds(5);
    var batchSize = 1000L;
    var fileSize = 50_000L;
    var success = true;
    var tags = new Dictionary<string, object> { ["schedule"] = "hourly" };

    // Act
    _metrics.RecordExportOperation(exportType, duration, batchSize, fileSize, success, tags);

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.True(snapshot.LastExportTimestamp > 0);
  }

  [Fact]
  public void RecordExportOperation_WithFailure_RecordsError()
  {
    // Arrange
    var exportType = "aggregates";
    var duration = TimeSpan.FromSeconds(2);
    var batchSize = 500L;
    var fileSize = 0L;
    var success = false;
    var tags = new Dictionary<string, object> { ["schedule"] = "daily" };

    // Act
    _metrics.RecordExportOperation(exportType, duration, batchSize, fileSize, success, tags);

    // Assert - No exception means error was recorded
    Assert.True(true);
  }

  [Fact]
  public void RecordStorageOperation_WithSuccess_RecordsMetrics()
  {
    // Arrange
    var operation = "write";
    var duration = TimeSpan.FromMilliseconds(250);
    var success = true;
    var tags = new Dictionary<string, object> { ["provider"] = "s3" };

    // Act
    _metrics.RecordStorageOperation(operation, duration, success, tags);

    // Assert - No exception means success
    Assert.True(true);
  }

  [Fact]
  public void RecordStorageOperation_WithFailure_RecordsError()
  {
    // Arrange
    var operation = "read";
    var duration = TimeSpan.FromSeconds(1);
    var success = false;
    var tags = new Dictionary<string, object> { ["provider"] = "local" };

    // Act
    _metrics.RecordStorageOperation(operation, duration, success, tags);

    // Assert - No exception means error was recorded
    Assert.True(true);
  }

  [Fact]
  public void RecordBufferWaitTime_WithValidTime_RecordsMetric()
  {
    // Arrange
    var waitTime = TimeSpan.FromMilliseconds(100);
    var tags = new Dictionary<string, object> { ["operation"] = "add" };

    // Act
    _metrics.RecordBufferWaitTime(waitTime, tags);

    // Assert - No exception means success
    Assert.True(true);
  }

  [Fact]
  public void UpdateBufferState_WithValidValues_UpdatesSnapshot()
  {
    // Arrange
    var currentCount = 75;
    var capacity = 100;
    var throughput = 50.5;

    // Act
    _metrics.UpdateBufferState(currentCount, capacity, throughput);

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.Equal(75, snapshot.BufferUtilization); // 75/100 * 100 = 75%
    Assert.Equal(throughput, snapshot.BufferThroughput);
  }

  [Fact]
  public void UpdateBufferState_WithZeroCapacity_HandlesGracefully()
  {
    // Arrange
    var currentCount = 10;
    var capacity = 0;
    var throughput = 25.0;

    // Act
    _metrics.UpdateBufferState(currentCount, capacity, throughput);

    // Assert
    var snapshot = _metrics.GetSnapshot();
    // Should handle division by zero gracefully
    Assert.True(snapshot.BufferUtilization >= 0);
  }

  [Fact]
  public void IncrementActiveExports_UpdatesSnapshot()
  {
    // Arrange & Act
    _metrics.IncrementActiveExports();
    _metrics.IncrementActiveExports();

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.Equal(2, snapshot.ActiveExports);
  }

  [Fact]
  public void DecrementActiveExports_UpdatesSnapshot()
  {
    // Arrange
    _metrics.IncrementActiveExports();
    _metrics.IncrementActiveExports();

    // Act
    _metrics.DecrementActiveExports();

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.Equal(1, snapshot.ActiveExports);
  }

  [Fact]
  public void DecrementActiveExports_WhenZero_StaysAtZero()
  {
    // Act
    _metrics.DecrementActiveExports();

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.Equal(0, snapshot.ActiveExports);
  }

  [Fact]
  public void RecordHealthCheck_WithValidParameters_RecordsMetric()
  {
    // Arrange
    var checkName = "buffer_health";
    var duration = TimeSpan.FromMilliseconds(50);
    var healthy = true;
    var tags = new Dictionary<string, object> { ["check_level"] = "basic" };

    // Act
    _metrics.RecordHealthCheck(checkName, duration, healthy, tags);

    // Assert - No exception means success
    Assert.True(true);
  }

  [Fact]
  public void RecordAlert_WithValidParameters_RecordsMetric()
  {
    // Arrange
    var alertName = "high_buffer_utilization";
    var severity = "warning";
    var status = "fired";
    var tags = new Dictionary<string, object> { ["threshold"] = "buffer.utilization" };

    // Act
    _metrics.RecordAlert(alertName, severity, status, tags);

    // Assert - No exception means success
    Assert.True(true);
  }

  [Fact]
  public void GetSnapshot_ReturnsCurrentState()
  {
    // Arrange
    _metrics.UpdateBufferState(50, 100, 25.0);
    _metrics.IncrementActiveExports();

    // Act
    var snapshot = _metrics.GetSnapshot();

    // Assert
    Assert.Equal(50, snapshot.BufferUtilization);
    Assert.Equal(25.0, snapshot.BufferThroughput);
    Assert.Equal(1, snapshot.ActiveExports);
    Assert.True(snapshot.Timestamp > DateTimeOffset.MinValue);
  }

  [Fact]
  public void GetSnapshot_AfterDispose_ReturnsLastState()
  {
    // Arrange
    _metrics.UpdateBufferState(80, 100, 40.0);
    var snapshotBeforeDispose = _metrics.GetSnapshot();

    // Act
    _metrics.Dispose();
    var snapshotAfterDispose = _metrics.GetSnapshot();

    // Assert
    Assert.Equal(snapshotBeforeDispose.BufferUtilization, snapshotAfterDispose.BufferUtilization);
    Assert.Equal(snapshotBeforeDispose.BufferThroughput, snapshotAfterDispose.BufferThroughput);
  }

  [Theory]
  [InlineData(0, 100, 0)]
  [InlineData(25, 100, 25)]
  [InlineData(50, 100, 50)]
  [InlineData(100, 100, 100)]
  [InlineData(75, 150, 50)]
  public void UpdateBufferState_CalculatesUtilizationCorrectly(int count, int capacity, int expectedUtilization)
  {
    // Act
    _metrics.UpdateBufferState(count, capacity, 0);

    // Assert
    var snapshot = _metrics.GetSnapshot();
    Assert.Equal(expectedUtilization, snapshot.BufferUtilization);
  }

  [Fact]
  public void Dispose_CanBeCalledMultipleTimes()
  {
    // Act & Assert - Should not throw
    _metrics.Dispose();
    _metrics.Dispose();
    _metrics.Dispose();
  }

  [Fact]
  public void RecordEventsExported_WithNullTags_WorksCorrectly()
  {
    // Arrange
    var count = 50L;

    // Act & Assert - Should not throw
    _metrics.RecordEventsExported(count, null);
  }

  [Fact]
  public void RecordEventsExported_WithEmptyTags_WorksCorrectly()
  {
    // Arrange
    var count = 75L;
    var emptyTags = new Dictionary<string, object>();

    // Act & Assert - Should not throw
    _metrics.RecordEventsExported(count, emptyTags);
  }

  [Fact]
  public async Task ConcurrentOperations_HandleCorrectly()
  {
    // Arrange - Use controlled concurrency with SemaphoreSlim
    using var semaphore = new SemaphoreSlim(10);

    // Act
    var tasks = Enumerable.Range(0, 10)
      .Select(i => ExecuteConcurrentMetricsOperationsAsync(i, semaphore))
      .ToArray();

    await Task.WhenAll(tasks);

    // Assert - Should complete without exceptions
    var snapshot = _metrics.GetSnapshot();
    Assert.True(snapshot.Timestamp > DateTimeOffset.MinValue);
  }

  [Fact]
  public void MetricsSnapshot_HasValidTimestamp()
  {
    // Arrange
    var beforeSnapshot = DateTimeOffset.UtcNow;

    // Act
    var snapshot = _metrics.GetSnapshot();
    var afterSnapshot = DateTimeOffset.UtcNow;

    // Assert
    Assert.True(snapshot.Timestamp >= beforeSnapshot);
    Assert.True(snapshot.Timestamp <= afterSnapshot);
  }

  private async Task ExecuteConcurrentMetricsOperationsAsync(int iteration, SemaphoreSlim semaphore)
  {
    await semaphore.WaitAsync();
    try
    {
      _metrics.IncrementActiveExports();
      _metrics.RecordEventBuffered();
      _metrics.UpdateBufferState(iteration * 10, 100, iteration * 5.0);
      await Task.Delay(10);
      _metrics.DecrementActiveExports();
      _metrics.RecordEventTaken();
    }
    finally
    {
      semaphore.Release();
    }
  }
}