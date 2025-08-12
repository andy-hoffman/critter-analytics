using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Models;
using Xunit;

namespace Critter.Analytics.UnitTests.Buffering
{
  public class CircularBufferTests : IDisposable
  {
    private readonly ILogger<CircularBuffer> _logger;
    private readonly List<CircularBuffer> _buffers = new();

    public CircularBufferTests()
    {
      _logger = Substitute.For<ILogger<CircularBuffer>>();
    }

    public void Dispose()
    {
      foreach (var buffer in _buffers)
      {
        buffer?.Dispose();
      }
    }

    private CircularBuffer CreateBuffer(int capacity = 100)
    {
      var buffer = new CircularBuffer(capacity, _logger);
      _buffers.Add(buffer);
      return buffer;
    }

    private BufferedEvent CreateTestEvent(string id = null)
    {
      return new BufferedEvent
      {
        Event = new { Id = id ?? Guid.NewGuid().ToString(), Type = "TestEvent" },
        StreamId = Guid.NewGuid().ToString(),
        StreamType = "TestStream",
        Timestamp = DateTimeOffset.UtcNow
      };
    }

    [Fact]
    public void Constructor_WithInvalidCapacity_ThrowsArgumentException()
    {
      // Act & Assert
      Assert.Throws<ArgumentException>(() => new CircularBuffer(0, _logger));
      Assert.Throws<ArgumentException>(() => new CircularBuffer(-1, _logger));
    }

    [Fact]
    public void Constructor_WithNullLogger_ThrowsArgumentNullException()
    {
      // Act & Assert
      Assert.Throws<ArgumentNullException>(() => new CircularBuffer(100, null!));
    }

    [Fact]
    public void TryAdd_WithValidEvent_AddsSuccessfully()
    {
      // Arrange
      var buffer = CreateBuffer();
      var @event = CreateTestEvent("test-1");

      // Act
      var result = buffer.TryAdd(@event);

      // Assert
      Assert.True(result);
      Assert.Equal(1, buffer.Count);
      Assert.Equal(1, buffer.Metrics.ItemsAdded);
      Assert.Equal(0, buffer.Metrics.ItemsDropped);
    }

    [Fact]
    public void TryAdd_WhenFull_OverwritesOldestItem()
    {
      // Arrange
      var buffer = CreateBuffer(capacity: 3);
      
      // Fill the buffer
      buffer.TryAdd(CreateTestEvent("first"));
      buffer.TryAdd(CreateTestEvent("second"));
      buffer.TryAdd(CreateTestEvent("third"));
      
      Assert.Equal(3, buffer.Count);

      // Act - Add one more, should overwrite "first"
      var result = buffer.TryAdd(CreateTestEvent("fourth"));

      // Assert
      Assert.True(result);
      Assert.Equal(3, buffer.Count); // Still at capacity
      Assert.Equal(4, buffer.Metrics.ItemsAdded);
      Assert.Equal(1, buffer.Metrics.ItemsDropped); // One overwritten
      
      // Verify by taking all items
      var items = new List<BufferedEvent>();
      while (buffer.TryTake(out var item))
      {
        items.Add(item!);
      }
      
      Assert.Equal(3, items.Count);
      Assert.Equal("second", (items[0].Event as dynamic).Id);
      Assert.Equal("third", (items[1].Event as dynamic).Id);
      Assert.Equal("fourth", (items[2].Event as dynamic).Id);
    }

    [Fact]
    public void TryTake_FromEmptyBuffer_ReturnsFalse()
    {
      // Arrange
      var buffer = CreateBuffer();

      // Act
      var result = buffer.TryTake(out var item);

      // Assert
      Assert.False(result);
      Assert.Null(item);
    }

    [Fact]
    public void TryTake_WithItems_ReturnsInFIFOOrder()
    {
      // Arrange
      var buffer = CreateBuffer();
      buffer.TryAdd(CreateTestEvent("1"));
      buffer.TryAdd(CreateTestEvent("2"));
      buffer.TryAdd(CreateTestEvent("3"));

      // Act & Assert
      Assert.True(buffer.TryTake(out var item1));
      Assert.Equal("1", (item1!.Event as dynamic).Id);
      
      Assert.True(buffer.TryTake(out var item2));
      Assert.Equal("2", (item2!.Event as dynamic).Id);
      
      Assert.True(buffer.TryTake(out var item3));
      Assert.Equal("3", (item3!.Event as dynamic).Id);
      
      Assert.False(buffer.TryTake(out _));
    }

    [Fact]
    public async Task TakeBatchAsync_ReturnsAvailableItems()
    {
      // Arrange
      var buffer = CreateBuffer();
      for (int i = 0; i < 5; i++)
      {
        buffer.TryAdd(CreateTestEvent($"event-{i}"));
      }

      // Act
      var batch = await buffer.TakeBatchAsync(3, TimeSpan.FromSeconds(1));

      // Assert
      Assert.Equal(3, batch.Count);
      Assert.Equal(2, buffer.Count); // 2 remaining
      Assert.Equal("event-0", (batch[0].Event as dynamic).Id);
      Assert.Equal("event-1", (batch[1].Event as dynamic).Id);
      Assert.Equal("event-2", (batch[2].Event as dynamic).Id);
    }

    [Fact]
    public async Task TakeBatchAsync_WithTimeout_ReturnsPartialBatch()
    {
      // Arrange
      var buffer = CreateBuffer();
      buffer.TryAdd(CreateTestEvent("1"));

      // Act - Request 5 but only 1 available
      var batch = await buffer.TakeBatchAsync(5, TimeSpan.FromMilliseconds(50));

      // Assert
      Assert.Single(batch);
      Assert.Equal(0, buffer.Count);
    }

    [Fact]
    public void PeekAll_ReturnsItemsWithoutRemoving()
    {
      // Arrange
      var buffer = CreateBuffer();
      buffer.TryAdd(CreateTestEvent("1"));
      buffer.TryAdd(CreateTestEvent("2"));
      buffer.TryAdd(CreateTestEvent("3"));

      // Act
      var items = buffer.PeekAll();

      // Assert
      Assert.Equal(3, items.Count);
      Assert.Equal(3, buffer.Count); // Items still in buffer
      Assert.Equal("1", (items[0].Event as dynamic).Id);
      Assert.Equal("2", (items[1].Event as dynamic).Id);
      Assert.Equal("3", (items[2].Event as dynamic).Id);
    }

    [Fact]
    public void Clear_RemovesAllItems()
    {
      // Arrange
      var buffer = CreateBuffer();
      for (int i = 0; i < 5; i++)
      {
        buffer.TryAdd(CreateTestEvent());
      }
      Assert.Equal(5, buffer.Count);

      // Act
      buffer.Clear();

      // Assert
      Assert.Equal(0, buffer.Count);
      Assert.False(buffer.TryTake(out _));
    }

    [Fact]
    public async Task DrainAsync_RemovesAllItems()
    {
      // Arrange
      var buffer = CreateBuffer();
      for (int i = 0; i < 5; i++)
      {
        buffer.TryAdd(CreateTestEvent($"event-{i}"));
      }

      // Act
      var items = await buffer.DrainAsync();

      // Assert
      Assert.Equal(5, items.Count);
      Assert.Equal(0, buffer.Count);
      for (int i = 0; i < 5; i++)
      {
        Assert.Equal($"event-{i}", (items[i].Event as dynamic).Id);
      }
    }

    [Fact]
    public async Task ConcurrentAddAndTake_MaintainsConsistency()
    {
      // Arrange
      var buffer = CreateBuffer(capacity: 100);
      var itemCount = 1000;

      // Use controlled concurrency with SemaphoreSlim
      using var addSemaphore = new SemaphoreSlim(Environment.ProcessorCount);
      using var takeSemaphore = new SemaphoreSlim(Environment.ProcessorCount);

      // Act - Add and take concurrently
      var addTask = AddItemsConcurrentlyAsync(buffer, itemCount, addSemaphore);
      // Try to take up to half the items (but may get less due to circular overwrites)
      var takeTask = TakeItemsConcurrentlyAsync(buffer, itemCount / 2, takeSemaphore);

      var results = await Task.WhenAll(addTask, takeTask);
      var addedCount = results[0];
      var takenCount = results[1];

      // Assert
      Assert.Equal(itemCount, addedCount);
      Assert.True(takenCount > 0, "Should have taken at least some items");
      Assert.True(buffer.Count <= 100, "Buffer should not exceed capacity");
      
      // Since it's a circular buffer, some items may have been overwritten
      var totalProcessed = takenCount + buffer.Count;
      Assert.True(totalProcessed <= itemCount, "Can't have more items than were added");
    }

    [Fact]
    public void CircularOverwrite_MaintainsNewestItems()
    {
      // Arrange
      var buffer = CreateBuffer(capacity: 3);
      
      // Act - Add 10 items to a buffer of capacity 3
      for (int i = 0; i < 10; i++)
      {
        buffer.TryAdd(CreateTestEvent($"event-{i}"));
      }

      // Assert - Should have the last 3 items
      var items = buffer.PeekAll();
      Assert.Equal(3, items.Count);
      Assert.Equal("event-7", (items[0].Event as dynamic).Id);
      Assert.Equal("event-8", (items[1].Event as dynamic).Id);
      Assert.Equal("event-9", (items[2].Event as dynamic).Id);
      
      // Metrics should show overwrites
      Assert.Equal(10, buffer.Metrics.ItemsAdded);
      Assert.Equal(7, buffer.Metrics.ItemsDropped); // 7 items were overwritten
    }

    [Fact]
    public void Dispose_ReleasesResources()
    {
      // Arrange
      var buffer = new CircularBuffer(100, _logger);
      buffer.TryAdd(CreateTestEvent());

      // Act
      buffer.Dispose();

      // Assert
      Assert.Throws<ObjectDisposedException>(() => buffer.TryAdd(CreateTestEvent()));
      Assert.Throws<ObjectDisposedException>(() => buffer.TryTake(out _));
      
      // Should not throw on double dispose
      buffer.Dispose();
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(1000)]
    public void StressTest_LargeCapacity(int capacity)
    {
      // Arrange
      var buffer = CreateBuffer(capacity);
      var itemsToAdd = capacity * 3; // Add 3x capacity

      // Act
      for (int i = 0; i < itemsToAdd; i++)
      {
        Assert.True(buffer.TryAdd(CreateTestEvent($"event-{i}")));
      }

      // Assert
      Assert.Equal(capacity, buffer.Count);
      Assert.Equal(itemsToAdd, buffer.Metrics.ItemsAdded);
      Assert.Equal(itemsToAdd - capacity, buffer.Metrics.ItemsDropped);
      
      // Verify we have the last N items
      var items = buffer.PeekAll();
      Assert.Equal(capacity, items.Count);
      var firstExpectedId = itemsToAdd - capacity;
      for (int i = 0; i < capacity; i++)
      {
        Assert.Equal($"event-{firstExpectedId + i}", (items[i].Event as dynamic).Id);
      }
    }

    [Fact]
    public async Task MultipleConsumers_CanDrainBuffer()
    {
      // Arrange
      var buffer = CreateBuffer(capacity: 100);
      for (int i = 0; i < 100; i++)
      {
        buffer.TryAdd(CreateTestEvent($"event-{i}"));
      }

      var allTaken = new ConcurrentBag<string>();

      // Use controlled concurrency with SemaphoreSlim
      using var semaphore = new SemaphoreSlim(5);

      // Act - Multiple consumers
      var tasks = Enumerable.Range(0, 5)
        .Select(consumerId => ConsumeFromBufferAsync(buffer, allTaken, semaphore))
        .ToArray();

      await Task.WhenAll(tasks);

      // Assert
      Assert.Equal(100, allTaken.Count);
      Assert.Equal(0, buffer.Count);
      Assert.Equal(100, allTaken.Distinct().Count()); // All unique
    }

    private async Task<int> AddItemsConcurrentlyAsync(CircularBuffer buffer, int itemCount, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      var addedCount = 0;
      try
      {
        for (int i = 0; i < itemCount; i++)
        {
          if (buffer.TryAdd(CreateTestEvent($"event-{i}")))
          {
            addedCount++;
          }
          if (i % 10 == 0)
          {
            await Task.Yield(); // Allow other tasks to run
          }
        }
      }
      finally
      {
        semaphore.Release();
      }
      return addedCount;
    }

    private async Task<int> TakeItemsConcurrentlyAsync(CircularBuffer buffer, int maxItemsToTake, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      var takenCount = 0;
      var emptyAttempts = 0;
      const int maxEmptyAttempts = 10;
      try
      {
        while (takenCount < maxItemsToTake && emptyAttempts < maxEmptyAttempts)
        {
          if (buffer.TryTake(out _))
          {
            takenCount++;
            emptyAttempts = 0; // Reset on success
          }
          else
          {
            emptyAttempts++;
            await Task.Delay(10); // Wait a bit for items to be added
          }
        }
      }
      finally
      {
        semaphore.Release();
      }
      return takenCount;
    }

    private async Task ConsumeFromBufferAsync(CircularBuffer buffer, ConcurrentBag<string> allTaken, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      try
      {
        var batch = await buffer.TakeBatchAsync(25, TimeSpan.FromSeconds(1));
        foreach (var item in batch)
        {
          var id = (item.Event as dynamic)?.Id as string;
          if (id != null)
          {
            allTaken.Add(id);
          }
        }
      }
      finally
      {
        semaphore.Release();
      }
    }
  }
}