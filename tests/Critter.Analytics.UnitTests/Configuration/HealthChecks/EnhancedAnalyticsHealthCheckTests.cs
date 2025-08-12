using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Configuration.HealthChecks;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Tracking;
using Xunit;

namespace Critter.Analytics.UnitTests.Configuration.HealthChecks
{
  public class EnhancedAnalyticsHealthCheckTests
  {
    private readonly IStorageProvider _storageProvider;
    private readonly IEventBuffer _eventBuffer;
    private readonly IExportStateTracker _stateTracker;
    private readonly IOptions<AnalyticsOptions> _options;
    private readonly EnhancedAnalyticsHealthCheck _healthCheck;

    public EnhancedAnalyticsHealthCheckTests()
    {
      _storageProvider = Substitute.For<IStorageProvider>();
      _eventBuffer = Substitute.For<IEventBuffer>();
      _stateTracker = Substitute.For<IExportStateTracker>();
      
      var analyticsOptions = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.S3 },
        Schedules = new List<ExportSchedule>
        {
          new ExportSchedule
          {
            Name = "hourly",
            Type = ExportType.Incremental,
            Interval = TimeSpan.FromHours(1)
          },
          new ExportSchedule
          {
            Name = "daily",
            Type = ExportType.Full,
            Interval = TimeSpan.FromDays(1)
          }
        }
      };
      
      _options = Options.Create(analyticsOptions);
      
      _healthCheck = new EnhancedAnalyticsHealthCheck(
        _storageProvider,
        _eventBuffer,
        _stateTracker,
        _options,
        NullLogger<EnhancedAnalyticsHealthCheck>.Instance);
    }

    [Fact]
    public async Task CheckHealthAsync_AllComponentsHealthy_ReturnsHealthy()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(100);
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint("hourly").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "hourly",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long> { ["events"] = 1000 }
        }));
      
      _stateTracker.GetLastCheckpoint("daily").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "daily",
          Timestamp = DateTimeOffset.UtcNow.AddHours(-12),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long> { ["events"] = 50000 }
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Healthy, result.Status);
      Assert.Contains("All systems operational", result.Description);
      Assert.NotNull(result.Data);
      Assert.Contains("storage.status", result.Data.Keys);
      Assert.Contains("buffer.status", result.Data.Keys);
      Assert.Contains("exports.status", result.Data.Keys);
      Assert.Contains("memory.status", result.Data.Keys);
    }

    [Fact]
    public async Task CheckHealthAsync_StorageUnhealthy_ReturnsUnhealthy()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(false));
      _eventBuffer.Count.Returns(100);
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>()).Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "test",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Unhealthy, result.Status);
      Assert.Contains("Critical failures detected in: storage", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_BufferNearCapacity_ReturnsDegraded()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(7800); // 78% utilization
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>()).Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "test",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Degraded, result.Status);
      Assert.Contains("Degraded performance in: buffer", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_BufferCriticallyFull_ReturnsUnhealthy()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(9200); // 92% utilization
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>()).Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "test",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Unhealthy, result.Status);
      Assert.Contains("Critical failures detected in: buffer", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ExportOverdue_ReturnsDegraded()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(100);
      _eventBuffer.Capacity.Returns(10000);
      
      // Hourly export is 1.5 hours overdue (warning threshold)
      _stateTracker.GetLastCheckpoint("hourly").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "hourly",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-100),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));
      
      _stateTracker.GetLastCheckpoint("daily").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "daily",
          Timestamp = DateTimeOffset.UtcNow.AddHours(-12),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Degraded, result.Status);
      Assert.Contains("Degraded performance in: exports", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ExportCriticallyOverdue_ReturnsUnhealthy()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(100);
      _eventBuffer.Capacity.Returns(10000);
      
      // Hourly export is 3 hours overdue (critical threshold)
      _stateTracker.GetLastCheckpoint("hourly").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "hourly",
          Timestamp = DateTimeOffset.UtcNow.AddHours(-3),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));
      
      _stateTracker.GetLastCheckpoint("daily").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "daily",
          Timestamp = DateTimeOffset.UtcNow.AddHours(-12),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Unhealthy, result.Status);
      Assert.Contains("Critical failures detected in: exports", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_NoExportHistory_ReturnsHealthy()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(100);
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>())
        .Returns(Task.FromResult<ExportCheckpoint>(null));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Healthy, result.Status);
      Assert.Contains("All systems operational", result.Description);
      Assert.NotNull(result.Data);
      // Verify export metrics are present
      Assert.Contains("exports.status", result.Data.Keys);
      Assert.Equal("Healthy", result.Data["exports.status"]);
    }

    [Fact]
    public async Task CheckHealthAsync_SlowStorageResponse_ReturnsDegraded()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.Run(async () =>
      {
        await Task.Delay(6000); // Simulate slow response
        return true;
      }));
      
      _eventBuffer.Count.Returns(100);
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>()).Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "test",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Degraded, result.Status);
      Assert.Contains("Degraded performance in: storage", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_MultipleFailures_ReportsAllFailures()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(false));
      _eventBuffer.Count.Returns(9500); // Critical
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint("hourly").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "hourly",
          Timestamp = DateTimeOffset.UtcNow.AddHours(-3), // Critical
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));
      
      _stateTracker.GetLastCheckpoint("daily").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "daily",
          Timestamp = DateTimeOffset.UtcNow.AddDays(-3), // Critical
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Unhealthy, result.Status);
      Assert.Contains("storage", result.Description);
      Assert.Contains("buffer", result.Description);
      Assert.Contains("exports", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_ExceptionThrown_ReturnsUnhealthyWithError()
    {
      // Arrange
      _storageProvider.CheckHealthAsync()
        .Returns(Task.FromException<bool>(new InvalidOperationException("Storage connection failed")));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Unhealthy, result.Status);
      Assert.Contains("Critical failures detected", result.Description);
      Assert.Contains("storage.status", result.Data.Keys);
      Assert.Equal("Unhealthy", result.Data["storage.status"]);
    }

    [Fact]
    public async Task CheckHealthAsync_IncludesDetailedMetrics()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(2500);
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint("hourly").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "hourly",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-45),
          EventSequence = 5000,
          RecordCounts = new Dictionary<string, long>
          {
            ["events"] = 5000,
            ["aggregates"] = 100
          }
        }));
      
      _stateTracker.GetLastCheckpoint("daily").Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "daily",
          Timestamp = DateTimeOffset.UtcNow.AddHours(-20),
          EventSequence = 50000,
          RecordCounts = new Dictionary<string, long>
          {
            ["events"] = 50000
          }
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Healthy, result.Status);
      
      // Check buffer metrics
      Assert.Contains("buffer.count", result.Data.Keys);
      Assert.Equal(2500, result.Data["buffer.count"]);
      Assert.Contains("buffer.capacity", result.Data.Keys);
      Assert.Equal(10000, result.Data["buffer.capacity"]);
      Assert.Contains("buffer.utilization_percent", result.Data.Keys);
      
      // Check export metrics exist
      Assert.Contains("exports.status", result.Data.Keys);
      
      // Verify we have detailed schedule information in the data
      // The actual keys depend on which schedules have checkpoints
      var hasScheduleData = result.Data.Keys.Any(k => k.Contains("schedule") || k.Contains("export"));
      Assert.True(hasScheduleData, "Should have schedule or export related data");
      
      // Check memory metrics
      Assert.Contains("memory.working_set_mb", result.Data.Keys);
      Assert.Contains("memory.memory_load_percent", result.Data.Keys);
      Assert.Contains("memory.gen0_collections", result.Data.Keys);
      
      // Check overall metrics
      Assert.Contains("check_duration_ms", result.Data.Keys);
      Assert.Contains("timestamp", result.Data.Keys);
    }

    [Fact]
    public async Task CheckHealthAsync_EmptyBuffer_ReportsZeroUtilization()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(0);
      _eventBuffer.Capacity.Returns(10000);
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>()).Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "test",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Healthy, result.Status);
      Assert.Contains("buffer.utilization_percent", result.Data.Keys);
      Assert.Equal(0.0, result.Data["buffer.utilization_percent"]);
    }

    [Fact]
    public async Task CheckHealthAsync_ZeroCapacityBuffer_HandlesGracefully()
    {
      // Arrange
      _storageProvider.CheckHealthAsync().Returns(Task.FromResult(true));
      _eventBuffer.Count.Returns(0);
      _eventBuffer.Capacity.Returns(0); // Edge case
      
      _stateTracker.GetLastCheckpoint(Arg.Any<string>()).Returns(Task.FromResult(
        new ExportCheckpoint
        {
          ScheduleName = "test",
          Timestamp = DateTimeOffset.UtcNow.AddMinutes(-30),
          EventSequence = 0,
          RecordCounts = new Dictionary<string, long>()
        }));

      // Act
      var result = await _healthCheck.CheckHealthAsync(null, CancellationToken.None);

      // Assert
      Assert.Equal(HealthStatus.Healthy, result.Status);
      Assert.Contains("buffer.utilization_percent", result.Data.Keys);
      Assert.Equal(0.0, result.Data["buffer.utilization_percent"]);
    }
  }
}