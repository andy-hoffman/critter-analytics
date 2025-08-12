using System.Buffers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.RealTime;
using Critter.Analytics.Core.Writers;
using Xunit;

namespace Critter.Analytics.UnitTests.RealTime;

public class MemoryManagementTests
{
  private readonly RealTimeExportService _service;
  private readonly IEventBuffer _eventBuffer;
  private readonly IStorageProvider _storageProvider;
  private readonly IParquetWriter _parquetWriter;
  private readonly MicroBatchProcessor _batchProcessor;
  private readonly BackpressureManager _backpressureManager;
  private readonly AdaptiveBatching _adaptiveBatching;
  private readonly ILogger<RealTimeExportService> _logger;
  private readonly AnalyticsOptions _options;

  public MemoryManagementTests()
  {
    _eventBuffer = Substitute.For<IEventBuffer>();
    _storageProvider = Substitute.For<IStorageProvider>();
    _parquetWriter = Substitute.For<IParquetWriter>();
    
    // MicroBatchProcessor needs IPartitionStrategy
    var partitionStrategy = Substitute.For<IPartitionStrategy>();
    _batchProcessor = new MicroBatchProcessor(
      partitionStrategy,
      Substitute.For<ILogger<MicroBatchProcessor>>());
    
    _backpressureManager = new BackpressureManager(
      Substitute.For<ILogger<BackpressureManager>>(),
      new Critter.Analytics.Core.RealTime.BackpressureOptions { MemoryThresholdMB = 100 });
    _adaptiveBatching = new AdaptiveBatching(
      Substitute.For<ILogger<AdaptiveBatching>>());
    _logger = Substitute.For<ILogger<RealTimeExportService>>();
    
    _options = new AnalyticsOptions
    {
      RealTimeExport = new RealTimeExportOptions
      {
        MaxMemoryUsageMB = 100,
        MaxConcurrentWrites = 3
      }
    };

    _service = new RealTimeExportService(
      _eventBuffer,
      _storageProvider,
      _parquetWriter,
      _batchProcessor,
      _backpressureManager,
      _adaptiveBatching,
      Options.Create(_options),
      _logger);
  }

  [Fact]
  public void GetPooledMemory_ShouldReturnValidMemoryOwner()
  {
    // Act
    using var memory = _service.GetPooledMemory(1024);
    
    // Assert
    memory.ShouldNotBeNull();
    memory.Memory.Length.ShouldBeGreaterThanOrEqualTo(1024);
  }

  [Fact]
  public void RentBuffer_ShouldReturnValidByteArray()
  {
    // Act
    var buffer = _service.RentBuffer(512);
    
    try
    {
      // Assert
      buffer.ShouldNotBeNull();
      buffer.Length.ShouldBeGreaterThanOrEqualTo(512);
    }
    finally
    {
      // Clean up
      _service.ReturnBuffer(buffer);
    }
  }

  [Fact]
  public void ReturnBuffer_ShouldHandleNullGracefully()
  {
    // Act & Assert - should not throw
    Should.NotThrow(() => _service.ReturnBuffer(null));
  }

  [Fact]
  public void ReturnBuffer_WithClearFlag_ShouldReturnToPool()
  {
    // Arrange
    var buffer = _service.RentBuffer(256);
    
    // Fill buffer with data
    for (int i = 0; i < buffer.Length && i < 10; i++)
    {
      buffer[i] = 42;
    }
    
    // Act & Assert - should not throw
    Should.NotThrow(() => _service.ReturnBuffer(buffer, clearBuffer: true));
    
    // Assert
    buffer.ShouldNotBeNull();
  }


  [Fact]
  public void AdaptiveBatching_ReduceBatchSize_ShouldReduceByCorrectPercentage()
  {
    // Arrange
    var adaptiveBatching = new AdaptiveBatching(
      Substitute.For<ILogger<AdaptiveBatching>>(),
      new AdaptiveBatchingOptions { InitialBatchSize = 1000, MinBatchSize = 100 });
    
    var initialSize = adaptiveBatching.GetOptimalBatchSize();
    
    // Act
    adaptiveBatching.ReduceBatchSize();
    var newSize = adaptiveBatching.GetOptimalBatchSize();
    
    // Assert
    newSize.ShouldBeLessThan(initialSize);
    newSize.ShouldBe((int)(initialSize * 0.75)); // 25% reduction
  }

  [Fact]
  public void AdaptiveBatching_IncreaseBatchSize_ShouldIncreaseByCorrectPercentage()
  {
    // Arrange
    var adaptiveBatching = new AdaptiveBatching(
      Substitute.For<ILogger<AdaptiveBatching>>(),
      new AdaptiveBatchingOptions { InitialBatchSize = 1000, MaxBatchSize = 2000 });
    
    var initialSize = adaptiveBatching.GetOptimalBatchSize();
    
    // Act - wait to avoid the time check
    Thread.Sleep(10100); // Wait more than 10 seconds
    adaptiveBatching.IncreaseBatchSize();
    var newSize = adaptiveBatching.GetOptimalBatchSize();
    
    // Assert
    newSize.ShouldBeGreaterThan(initialSize);
    newSize.ShouldBe((int)(initialSize * 1.1)); // 10% increase
  }

  [Fact]
  public void BackpressureManager_ApplyStrictThrottling_ShouldIncreaseFailures()
  {
    // Arrange
    var backpressureManager = new BackpressureManager(
      Substitute.For<ILogger<BackpressureManager>>(),
      new Critter.Analytics.Core.RealTime.BackpressureOptions { FailureThreshold = 3 });
    
    var initialMetrics = backpressureManager.GetMetrics();
    
    // Act
    backpressureManager.ApplyStrictThrottling();
    var newMetrics = backpressureManager.GetMetrics();
    
    // Assert
    newMetrics.ConsecutiveWriteFailures.ShouldBeGreaterThanOrEqualTo(6); // threshold * 2
    newMetrics.IsBackpressureActive.ShouldBeTrue();
  }
}