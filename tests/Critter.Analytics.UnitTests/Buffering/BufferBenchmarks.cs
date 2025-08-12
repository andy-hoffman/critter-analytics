using System;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using Microsoft.Extensions.Logging.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Buffering
{
  [MemoryDiagnoser]
  [ThreadingDiagnoser]
  [SimpleJob(RuntimeMoniker.Net90)]
  [Config(typeof(Config))]
  public class BufferBenchmarks
  {
    private class Config : ManualConfig
    {
      public Config()
      {
        WithOptions(ConfigOptions.DisableOptimizationsValidator);
      }
    }

    private ChannelEventBuffer _channelBuffer = null!;
    private CircularBuffer _circularBuffer = null!;
    private BufferedEvent _testEvent = null!;

    [Params(100, 1000, 10000)]
    public int BufferCapacity { get; set; }

    [Params(1, 10, 100)]
    public int BatchSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
      _channelBuffer = new ChannelEventBuffer(
        BufferCapacity,
        BufferFullStrategy.Drop,
        NullLogger<ChannelEventBuffer>.Instance);
      
      _circularBuffer = new CircularBuffer(
        BufferCapacity,
        NullLogger<CircularBuffer>.Instance);
      
      _testEvent = new BufferedEvent
      {
        Event = new { Id = Guid.NewGuid(), Type = "BenchmarkEvent", Data = "Test data payload" },
        StreamId = Guid.NewGuid().ToString(),
        StreamType = "BenchmarkStream",
        Timestamp = DateTimeOffset.UtcNow
      };
    }

    [GlobalCleanup]
    public void Cleanup()
    {
      _channelBuffer?.Dispose();
      _circularBuffer?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public bool ChannelBuffer_TryAdd()
    {
      return _channelBuffer.TryAdd(_testEvent);
    }

    [Benchmark]
    public bool CircularBuffer_TryAdd()
    {
      return _circularBuffer.TryAdd(_testEvent);
    }

    [Benchmark]
    public async Task<bool> ChannelBuffer_TryAddAsync()
    {
      return await _channelBuffer.TryAddAsync(_testEvent);
    }

    [Benchmark]
    public bool ChannelBuffer_TryTake()
    {
      _channelBuffer.TryAdd(_testEvent);
      return _channelBuffer.TryTake(out _);
    }

    [Benchmark]
    public bool CircularBuffer_TryTake()
    {
      _circularBuffer.TryAdd(_testEvent);
      return _circularBuffer.TryTake(out _);
    }

    [Benchmark]
    public async Task<int> ChannelBuffer_TakeBatch()
    {
      // Pre-fill buffer
      for (int i = 0; i < BatchSize; i++)
      {
        _channelBuffer.TryAdd(_testEvent);
      }
      
      var batch = await _channelBuffer.TakeBatchAsync(BatchSize, TimeSpan.FromMilliseconds(10));
      return batch.Count;
    }

    [Benchmark]
    public async Task<int> CircularBuffer_TakeBatch()
    {
      // Pre-fill buffer
      for (int i = 0; i < BatchSize; i++)
      {
        _circularBuffer.TryAdd(_testEvent);
      }
      
      var batch = await _circularBuffer.TakeBatchAsync(BatchSize, TimeSpan.FromMilliseconds(10));
      return batch.Count;
    }

    [Benchmark]
    public void ChannelBuffer_AddTakeCycle()
    {
      _channelBuffer.TryAdd(_testEvent);
      _channelBuffer.TryTake(out _);
    }

    [Benchmark]
    public void CircularBuffer_AddTakeCycle()
    {
      _circularBuffer.TryAdd(_testEvent);
      _circularBuffer.TryTake(out _);
    }

    [Benchmark]
    public async Task ChannelBuffer_ConcurrentAddTake()
    {
      var addTask = AddItemsAsync(_channelBuffer);
      var takeTask = TakeItemsAsync(_channelBuffer);
      await Task.WhenAll(addTask, takeTask);
    }

    private async Task AddItemsAsync(ChannelEventBuffer buffer)
    {
      await Task.Yield(); // Ensure async context
      for (int i = 0; i < 100; i++)
      {
        buffer.TryAdd(_testEvent);
        if (i % 10 == 0) await Task.Yield();
      }
    }

    private async Task TakeItemsAsync(ChannelEventBuffer buffer)
    {
      await Task.Yield(); // Ensure async context
      for (int i = 0; i < 100; i++)
      {
        buffer.TryTake(out _);
        if (i % 10 == 0) await Task.Yield();
      }
    }

    [Benchmark]
    public async Task CircularBuffer_ConcurrentAddTake()
    {
      var addTask = AddItemsToCircularAsync(_circularBuffer);
      var takeTask = TakeItemsFromCircularAsync(_circularBuffer);
      await Task.WhenAll(addTask, takeTask);
    }

    private async Task AddItemsToCircularAsync(CircularBuffer buffer)
    {
      await Task.Yield(); // Ensure async context
      for (int i = 0; i < 100; i++)
      {
        buffer.TryAdd(_testEvent);
        if (i % 10 == 0) await Task.Yield();
      }
    }

    private async Task TakeItemsFromCircularAsync(CircularBuffer buffer)
    {
      await Task.Yield(); // Ensure async context
      for (int i = 0; i < 100; i++)
      {
        buffer.TryTake(out _);
        if (i % 10 == 0) await Task.Yield();
      }
    }
  }

  [MemoryDiagnoser]
  [SimpleJob(RuntimeMoniker.Net90)]
  public class BufferThroughputBenchmarks
  {
    private ChannelEventBuffer _channelBuffer = null!;
    private CircularBuffer _circularBuffer = null!;
    private BufferedEvent[] _events = null!;

    [Params(10000, 100000)]
    public int OperationCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
      _channelBuffer = new ChannelEventBuffer(
        10000,
        BufferFullStrategy.Drop,
        NullLogger<ChannelEventBuffer>.Instance);
      
      _circularBuffer = new CircularBuffer(
        10000,
        NullLogger<CircularBuffer>.Instance);
      
      _events = new BufferedEvent[OperationCount];
      for (int i = 0; i < OperationCount; i++)
      {
        _events[i] = new BufferedEvent
        {
          Event = new { Id = i, Type = "BenchmarkEvent" },
          StreamId = Guid.NewGuid().ToString(),
          StreamType = "BenchmarkStream",
          Timestamp = DateTimeOffset.UtcNow
        };
      }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
      _channelBuffer?.Dispose();
      _circularBuffer?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public int ChannelBuffer_Throughput()
    {
      int added = 0;
      for (int i = 0; i < OperationCount; i++)
      {
        if (_channelBuffer.TryAdd(_events[i]))
          added++;
      }
      
      int taken = 0;
      while (_channelBuffer.TryTake(out _))
      {
        taken++;
      }
      
      return added + taken;
    }

    [Benchmark]
    public int CircularBuffer_Throughput()
    {
      int added = 0;
      for (int i = 0; i < OperationCount; i++)
      {
        if (_circularBuffer.TryAdd(_events[i]))
          added++;
      }
      
      int taken = 0;
      while (_circularBuffer.TryTake(out _))
      {
        taken++;
      }
      
      return added + taken;
    }

    [Benchmark]
    public async Task<int> ChannelBuffer_AsyncThroughput()
    {
      var addTask = AddItemsAsyncWithCount();
      var takeTask = TakeItemsAsyncWithCount();
      var results = await Task.WhenAll(addTask, takeTask);
      return results[0] + results[1];
    }

    private async Task<int> AddItemsAsyncWithCount()
    {
      await Task.Yield(); // Ensure async context
      int added = 0;
      for (int i = 0; i < OperationCount; i++)
      {
        if (await _channelBuffer.TryAddAsync(_events[i]))
          added++;
        if (i % 100 == 0) await Task.Yield();
      }
      return added;
    }

    private async Task<int> TakeItemsAsyncWithCount()
    {
      await Task.Yield(); // Ensure async context
      int taken = 0;
      while (taken < OperationCount / 2)
      {
        var batch = await _channelBuffer.TakeBatchAsync(100, TimeSpan.FromMilliseconds(1));
        taken += batch.Count;
        if (batch.Count == 0)
          break;
        await Task.Yield();
      }
      return taken;
    }
  }
}