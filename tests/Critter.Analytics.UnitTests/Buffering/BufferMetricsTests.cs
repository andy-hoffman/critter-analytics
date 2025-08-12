using System;
using System.Threading;
using System.Threading.Tasks;
using Critter.Analytics.Core.Buffering;
using Xunit;

namespace Critter.Analytics.UnitTests.Buffering
{
  public class BufferMetricsTests
  {
    [Fact]
    public void InitialState_AllCountersAreZero()
    {
      // Arrange & Act
      var metrics = new BufferMetrics();

      // Assert
      Assert.Equal(0, metrics.ItemsAdded);
      Assert.Equal(0, metrics.ItemsDropped);
      Assert.Equal(0, metrics.ItemsTaken);
      Assert.Equal(0, metrics.BatchesTaken);
      Assert.Equal(0, metrics.TotalWaitTimeMs);
      Assert.Equal(0, metrics.PeakSize);
      Assert.Equal(0, metrics.CurrentSize);
      Assert.Equal(0, metrics.DropRate);
      Assert.Equal(0, metrics.AverageWaitTimeMs);
      Assert.Equal(0, metrics.AverageBatchSize);
    }

    [Fact]
    public void IncrementAdded_UpdatesMetrics()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act
      metrics.IncrementAdded();
      metrics.IncrementAdded();

      // Assert
      Assert.Equal(2, metrics.ItemsAdded);
      Assert.Equal(2, metrics.CurrentSize);
      Assert.Equal(2, metrics.PeakSize);
    }

    [Fact]
    public void IncrementDropped_UpdatesMetrics()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act
      metrics.IncrementDropped();
      metrics.IncrementDropped();
      metrics.IncrementDropped();

      // Assert
      Assert.Equal(3, metrics.ItemsDropped);
    }

    [Fact]
    public void IncrementTaken_UpdatesMetrics()
    {
      // Arrange
      var metrics = new BufferMetrics();
      metrics.IncrementAdded();
      metrics.IncrementAdded();
      metrics.IncrementAdded();

      // Act
      metrics.IncrementTaken();
      metrics.IncrementTaken(2);

      // Assert
      Assert.Equal(3, metrics.ItemsTaken);
      Assert.Equal(0, metrics.CurrentSize);
      Assert.Equal(3, metrics.PeakSize); // Peak remains
    }

    [Fact]
    public void PeakSize_TracksMaximumSize()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act
      // Add 5 items
      for (int i = 0; i < 5; i++)
      {
        metrics.IncrementAdded();
      }
      Assert.Equal(5, metrics.PeakSize);

      // Take 3 items
      metrics.IncrementTaken(3);
      Assert.Equal(2, metrics.CurrentSize);
      Assert.Equal(5, metrics.PeakSize); // Peak unchanged

      // Add 10 more
      for (int i = 0; i < 10; i++)
      {
        metrics.IncrementAdded();
      }

      // Assert
      Assert.Equal(12, metrics.CurrentSize);
      Assert.Equal(12, metrics.PeakSize); // New peak
    }

    [Fact]
    public void DropRate_CalculatesCorrectly()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act
      for (int i = 0; i < 70; i++)
      {
        metrics.IncrementAdded();
      }
      for (int i = 0; i < 30; i++)
      {
        metrics.IncrementDropped();
      }

      // Assert
      Assert.Equal(30.0, metrics.DropRate); // 30 out of 100 = 30%
    }

    [Fact]
    public void AverageWaitTime_CalculatesCorrectly()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act
      metrics.IncrementAdded();
      metrics.AddWaitTime(100);
      
      metrics.IncrementAdded();
      metrics.AddWaitTime(200);
      
      metrics.IncrementTaken();
      metrics.AddWaitTime(50);

      // Assert
      Assert.Equal(350, metrics.TotalWaitTimeMs);
      Assert.Equal(350.0 / 3, metrics.AverageWaitTimeMs); // 350ms / 3 operations
    }

    [Fact]
    public void AverageBatchSize_CalculatesCorrectly()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act
      metrics.IncrementTaken(10);
      metrics.IncrementBatchesTaken();
      
      metrics.IncrementTaken(20);
      metrics.IncrementBatchesTaken();
      
      metrics.IncrementTaken(30);
      metrics.IncrementBatchesTaken();

      // Assert
      Assert.Equal(60, metrics.ItemsTaken);
      Assert.Equal(3, metrics.BatchesTaken);
      Assert.Equal(20.0, metrics.AverageBatchSize); // 60 items / 3 batches
    }

    [Fact]
    public void Reset_ClearsAllMetrics()
    {
      // Arrange
      var metrics = new BufferMetrics();
      metrics.IncrementAdded();
      metrics.IncrementAdded();
      metrics.IncrementDropped();
      metrics.IncrementTaken();
      metrics.IncrementBatchesTaken();
      metrics.AddWaitTime(100);

      // Act
      metrics.Reset();

      // Assert
      Assert.Equal(0, metrics.ItemsAdded);
      Assert.Equal(0, metrics.ItemsDropped);
      Assert.Equal(0, metrics.ItemsTaken);
      Assert.Equal(0, metrics.BatchesTaken);
      Assert.Equal(0, metrics.TotalWaitTimeMs);
      Assert.Equal(1, metrics.PeakSize); // Reset to current size
      Assert.Equal(1, metrics.CurrentSize); // 2 added - 1 taken = 1
    }

    [Fact]
    public void GetSnapshot_ReturnsImmutableCopy()
    {
      // Arrange
      var metrics = new BufferMetrics();
      metrics.IncrementAdded();
      metrics.IncrementAdded();
      metrics.IncrementDropped();

      // Act
      var snapshot = metrics.GetSnapshot();
      
      // Modify original metrics
      metrics.IncrementAdded();
      metrics.IncrementDropped();

      // Assert - Snapshot unchanged
      Assert.Equal(2, snapshot.ItemsAdded);
      Assert.Equal(1, snapshot.ItemsDropped);
      Assert.Equal(3, metrics.ItemsAdded); // Original changed
      Assert.Equal(2, metrics.ItemsDropped); // Original changed
      Assert.True(snapshot.Timestamp <= DateTimeOffset.UtcNow);
      Assert.True(snapshot.Timestamp >= DateTimeOffset.UtcNow.AddSeconds(-1));
    }

    [Fact]
    public async Task ConcurrentOperations_MaintainConsistency()
    {
      // Arrange
      var metrics = new BufferMetrics();
      var iterations = 10000;

      // Act - Concurrent increments with controlled concurrency
      using var semaphore = new SemaphoreSlim(4);
      var tasks = new[]
      {
        IncrementAddedAsync(metrics, iterations, semaphore),
        IncrementDroppedAsync(metrics, iterations, semaphore),
        IncrementTakenAndBatchesAsync(metrics, iterations, semaphore),
        AddWaitTimesAsync(metrics, iterations, semaphore)
      };

      await Task.WhenAll(tasks);

      // Assert
      Assert.Equal(iterations, metrics.ItemsAdded);
      Assert.Equal(iterations, metrics.ItemsDropped);
      Assert.Equal(iterations, metrics.ItemsTaken);
      Assert.Equal(iterations, metrics.BatchesTaken);
      Assert.Equal(iterations, metrics.TotalWaitTimeMs);
    }

    [Fact]
    public void EdgeCases_HandledGracefully()
    {
      // Arrange
      var metrics = new BufferMetrics();

      // Act & Assert - Division by zero cases
      Assert.Equal(0, metrics.DropRate); // No attempts
      Assert.Equal(0, metrics.AverageWaitTimeMs); // No operations
      Assert.Equal(0, metrics.AverageBatchSize); // No batches

      // Single operation
      metrics.IncrementAdded();
      Assert.Equal(0, metrics.DropRate); // 0 drops out of 1 attempt
      
      metrics.IncrementDropped();
      Assert.Equal(50.0, metrics.DropRate); // 1 drop out of 2 attempts
    }

    private async Task IncrementAddedAsync(BufferMetrics metrics, int iterations, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      try
      {
        for (int i = 0; i < iterations; i++)
          metrics.IncrementAdded();
      }
      finally
      {
        semaphore.Release();
      }
    }

    private async Task IncrementDroppedAsync(BufferMetrics metrics, int iterations, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      try
      {
        for (int i = 0; i < iterations; i++)
          metrics.IncrementDropped();
      }
      finally
      {
        semaphore.Release();
      }
    }

    private async Task IncrementTakenAndBatchesAsync(BufferMetrics metrics, int iterations, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      try
      {
        for (int i = 0; i < iterations; i++)
        {
          metrics.IncrementTaken();
          metrics.IncrementBatchesTaken();
        }
      }
      finally
      {
        semaphore.Release();
      }
    }

    private async Task AddWaitTimesAsync(BufferMetrics metrics, int iterations, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      try
      {
        for (int i = 0; i < iterations; i++)
          metrics.AddWaitTime(1);
      }
      finally
      {
        semaphore.Release();
      }
    }
  }
}