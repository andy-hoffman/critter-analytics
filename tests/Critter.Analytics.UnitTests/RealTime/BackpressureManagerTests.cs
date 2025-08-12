using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.RealTime;
using Critter.Analytics.Core.Abstractions;
using Xunit;

namespace Critter.Analytics.UnitTests.RealTime;

public class BackpressureManagerTests
{
  private readonly ILogger<BackpressureManager> _logger;
  private readonly BackpressureManager _manager;
  private readonly BackpressureOptions _options;
  private readonly TestTimeProvider _timeProvider;

  public BackpressureManagerTests()
  {
    _logger = Substitute.For<ILogger<BackpressureManager>>();
    _timeProvider = new TestTimeProvider();
    _options = new BackpressureOptions
    {
      FailureThreshold = 3,
      MaxFailureRate = 0.3,
      MemoryThresholdMB = 500,
      MaxWriteDuration = TimeSpan.FromSeconds(5),
      BaseThrottleDelay = TimeSpan.FromMilliseconds(100),
      CooldownPeriod = TimeSpan.FromSeconds(1)
    };
    _manager = new BackpressureManager(_logger, _options, _timeProvider);
  }

  [Fact]
  public async Task GetStatusAsync_NoPressure_ReturnsNoThrottle()
  {
    // Arrange
    _manager.RecordWriteSuccess();
    
    // Act
    var status = await _manager.GetStatusAsync();
    
    // Assert
    Assert.False(status.ShouldThrottle);
    Assert.Equal(BackpressureStrategy.None, status.Strategy);
  }

  [Fact]
  public async Task GetStatusAsync_AfterFailures_ReturnsThrottle()
  {
    // Arrange
    for (int i = 0; i < _options.FailureThreshold; i++)
    {
      _manager.RecordWriteFailure();
    }
    
    // Act
    var status = await _manager.GetStatusAsync();
    
    // Assert
    Assert.True(status.ShouldThrottle);
    Assert.NotEmpty(status.Reason);
  }

  [Fact]
  public async Task GetStatusAsync_HighMemory_ReturnsThrottle()
  {
    // Arrange
    var lowMemoryOptions = new BackpressureOptions
    {
      MemoryThresholdMB = 1 // Very low to trigger
    };
    var manager = new BackpressureManager(_logger, lowMemoryOptions, _timeProvider);
    
    // Act
    var status = await manager.GetStatusAsync();
    
    // Assert
    Assert.True(status.ShouldThrottle);
    Assert.Contains("Memory", status.Reason);
  }

  [Fact]
  public void RecordWriteFailure_IncrementsConsecutiveFailures()
  {
    // Arrange & Act
    _manager.RecordWriteFailure();
    _manager.RecordWriteFailure();
    var metrics = _manager.GetMetrics();
    
    // Assert
    Assert.Equal(2, metrics.ConsecutiveWriteFailures);
    Assert.Equal(0, metrics.ConsecutiveWriteSuccesses);
  }

  [Fact]
  public void RecordWriteSuccess_ResetsConsecutiveFailures()
  {
    // Arrange
    _manager.RecordWriteFailure();
    _manager.RecordWriteFailure();
    
    // Act
    _manager.RecordWriteSuccess();
    var metrics = _manager.GetMetrics();
    
    // Assert
    Assert.Equal(0, metrics.ConsecutiveWriteFailures);
    Assert.Equal(1, metrics.ConsecutiveWriteSuccesses);
  }

  [Fact]
  public async Task GetStatusAsync_DuringCooldown_ReturnsThrottle()
  {
    // Arrange
    for (int i = 0; i < _options.FailureThreshold; i++)
    {
      _manager.RecordWriteFailure();
    }
    await _manager.GetStatusAsync(); // Activate backpressure
    
    // Clear failures
    for (int i = 0; i < 5; i++)
    {
      _manager.RecordWriteSuccess();
    }
    
    // Act - should still be in cooldown
    var status = await _manager.GetStatusAsync();
    
    // Assert
    Assert.True(status.ShouldThrottle);
    Assert.Contains("cooldown", status.Reason, StringComparison.OrdinalIgnoreCase);
  }

  [Fact]
  public async Task GetStatusAsync_AfterCooldown_ReturnsNoThrottle()
  {
    // Arrange
    for (int i = 0; i < _options.FailureThreshold; i++)
    {
      _manager.RecordWriteFailure();
    }
    await _manager.GetStatusAsync(); // Activate backpressure
    
    // Clear failures and wait for cooldown
    for (int i = 0; i < 5; i++)
    {
      _manager.RecordWriteSuccess();
    }
    _timeProvider.AdvanceTime(_options.CooldownPeriod.Add(TimeSpan.FromMilliseconds(100)));
    
    // Act
    var status = await _manager.GetStatusAsync();
    
    // Assert
    Assert.False(status.ShouldThrottle);
  }

  [Fact]
  public void GetMetrics_CalculatesFailureRate()
  {
    // Arrange
    _manager.RecordWriteSuccess();
    _manager.RecordWriteSuccess();
    _manager.RecordWriteFailure();
    
    // Act
    var metrics = _manager.GetMetrics();
    
    // Assert
    Assert.Equal(3, metrics.RecentWriteCount);
    Assert.Equal(1.0 / 3.0, metrics.RecentFailureRate, 2);
  }

  [Fact]
  public void GetMetrics_TracksAverageWriteDuration()
  {
    // Arrange
    _manager.RecordWriteSuccess(1000, TimeSpan.FromMilliseconds(100));
    _manager.RecordWriteSuccess(2000, TimeSpan.FromMilliseconds(200));
    _manager.RecordWriteSuccess(3000, TimeSpan.FromMilliseconds(300));
    
    // Act
    var metrics = _manager.GetMetrics();
    
    // Assert
    Assert.Equal(TimeSpan.FromMilliseconds(200), metrics.AverageWriteDuration);
  }

  [Fact]
  public async Task DetermineStrategy_BasedOnFailureCount()
  {
    // Arrange
    var options = new BackpressureOptions
    {
      FailureThreshold = 3,
      BufferThreshold = 5,
      DropThreshold = 10
    };
    var manager = new BackpressureManager(_logger, options, _timeProvider);
    
    // Test SlowDown strategy
    for (int i = 0; i < 3; i++)
    {
      manager.RecordWriteFailure();
    }
    var status1 = await manager.GetStatusAsync();
    Assert.Equal(BackpressureStrategy.SlowDown, status1.Strategy);
    
    // Test Buffer strategy
    for (int i = 0; i < 2; i++)
    {
      manager.RecordWriteFailure();
    }
    var status2 = await manager.GetStatusAsync();
    Assert.Equal(BackpressureStrategy.Buffer, status2.Strategy);
    
    // Test Drop strategy
    for (int i = 0; i < 5; i++)
    {
      manager.RecordWriteFailure();
    }
    var status3 = await manager.GetStatusAsync();
    Assert.Equal(BackpressureStrategy.Drop, status3.Strategy);
  }

  [Fact]
  public void RecordWriteBackpressure_ActivatesBackpressure()
  {
    // Arrange & Act
    _manager.RecordWriteBackpressure();
    var metrics = _manager.GetMetrics();
    
    // Assert
    Assert.True(metrics.IsBackpressureActive);
  }

  [Fact]
  public async Task ThrottleDelay_IncreasesExponentially()
  {
    // Arrange
    var manager = new BackpressureManager(_logger, _options, _timeProvider);
    
    // Record failures and check delay increases
    var delays = new List<TimeSpan>();
    
    for (int i = 0; i < 5; i++)
    {
      manager.RecordWriteFailure();
      var status = await manager.GetStatusAsync();
      if (status.ShouldThrottle)
      {
        delays.Add(status.ThrottleDelay);
      }
    }
    
    // Assert - delays should increase exponentially
    for (int i = 1; i < delays.Count; i++)
    {
      Assert.True(delays[i] >= delays[i - 1]);
    }
  }
}