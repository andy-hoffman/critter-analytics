# Product Requirements Document: Critter.Analytics Library

## Table of Contents
1. [Executive Summary](#executive-summary)
2. [Architecture Overview](#architecture-overview)
3. [Core Features](#core-features)
4. [Implementation Details](#implementation-details)
5. [Performance Optimizations](#performance-optimizations)
6. [Configuration](#configuration)
7. [Usage Examples](#usage-examples)
8. [Deployment Guide](#deployment-guide)
9. [Monitoring & Operations](#monitoring-operations)
10. [API Reference](#api-reference)

## Executive Summary

### Purpose
Create a reusable, drop-in analytics export library for Wolverine/Marten applications that automatically exports event-sourced data to Parquet files for analytics and data science use cases.

### Key Features
- **Zero-friction integration** - Single line setup with sensible defaults
- **Flexible scheduling** - Configurable full vs incremental exports using Wolverine's native scheduling
- **Performance optimized** - Micro-batching, write amplification mitigation, and intelligent buffering
- **Production ready** - Built-in monitoring, error handling, and backpressure management
- **Cloud native** - Support for S3, Azure Blob Storage, and Google Cloud Storage

### Target Users
- Development teams using Wolverine/Marten who need analytics capabilities
- Data science teams requiring access to event-sourced data
- Organizations looking to build data lakes from event stores

## Architecture Overview

```mermaid
graph TB
    A[Wolverine/Marten App] --> B[Analytics Library]
    B --> C[Event Interceptor]
    B --> D[Scheduled Exports]
    B --> E[Real-time Buffer]
    
    C --> E
    D --> F[Incremental Exporter]
    D --> G[Full Exporter]
    E --> H[Micro-batch Writer]
    
    F --> I[Parquet Files]
    G --> I
    H --> I
    
    I --> J[Cloud Storage]
    
    K[Wolverine Scheduler] --> D
    L[Configuration] --> B
```

### Components

1. **Event Interceptor**: Captures events in real-time without blocking
2. **Scheduled Exports**: Wolverine-based scheduling for full/incremental exports
3. **Real-time Buffer**: Memory-efficient buffering with automatic flushing
4. **Export Services**: Generic exporters for events, aggregates, and time-series
5. **Storage Abstraction**: Pluggable storage providers

## Core Features

### 1. Export Types

#### Event Streams
- Raw event data with full history
- Partitioned by date/hour/event type
- Includes metadata and causation/correlation IDs

#### Aggregate Snapshots
- Current state of aggregates
- Version information
- Configurable type selection

#### Time-Series Data
- Pre-aggregated metrics
- Configurable aggregation windows
- Custom projection support

### 2. Export Modes

#### Full Export
- Complete data snapshot
- Scheduled at configurable intervals
- Optimized for large-scale reads

#### Incremental Export
- Only changed data since last export
- Uses event sequence numbers for reliability
- Configurable lookback window for late events

#### Real-time Streaming
- Near real-time export (1-minute latency)
- Non-blocking event capture
- Automatic micro-batching

### 3. Storage Support
- Amazon S3
- Azure Blob Storage
- Google Cloud Storage
- Local filesystem (development)

## Implementation Details

### Package Structure

```
Critter.Analytics/
├── src/
│   ├── Core/
│   │   ├── Configuration/
│   │   ├── Exporters/
│   │   ├── Storage/
│   │   └── Monitoring/
│   ├── Wolverine/
│   │   ├── Handlers/
│   │   ├── Scheduling/
│   │   └── Interceptors/
│   └── Marten/
│       ├── Projections/
│       ├── Queries/
│       └── ChangeTracking/
└── tests/
```

### Core Implementation

```csharp
// Main library entry point
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMartenAnalytics(
        this IServiceCollection services,
        Action<AnalyticsOptionsBuilder> configure = null)
    {
        var builder = new AnalyticsOptionsBuilder();
        configure?.Invoke(builder);
        var options = builder.Build();
        
        services.AddSingleton(options);
        
        // Register core services
        services.AddSingleton<IExportStateTracker, MartenExportStateTracker>();
        services.AddSingleton<IEventBuffer, ChannelEventBuffer>();
        services.AddSingleton<IStorageProvider>(sp => 
            StorageProviderFactory.Create(options.Storage));
        
        // Register exporters
        services.AddScoped<IEventStreamExporter, EventStreamExporter>();
        services.AddScoped<IAggregateExporter, GenericAggregateExporter>();
        services.AddScoped<ITimeSeriesExporter, TimeSeriesExporter>();
        
        // Register Wolverine handlers for scheduling
        services.AddScoped<ScheduledExportHandler>();
        services.AddScoped<RunIncrementalExportHandler>();
        services.AddScoped<RunFullExportHandler>();
        
        // Register background services
        if (options.EnableRealTimeExport)
        {
            services.AddHostedService<RealTimeExportService>();
        }
        
        return services;
    }
    
    public static void UseAnalytics(this WolverineOptions wolverineOpts)
    {
        // Register message handlers
        wolverineOpts.Discovery.IncludeAssembly(typeof(ScheduledExportHandler).Assembly);
        
        // Configure durable scheduling
        wolverineOpts.Policies.UseDurableLocalQueues();
    }
    
    public static void AddAnalytics(this StoreOptions martenOpts, AnalyticsOptions options)
    {
        // Register event interceptor for real-time capture
        if (options.EnableRealTimeExport)
        {
            martenOpts.Events.AddEventInterceptor<AnalyticsEventInterceptor>();
        }
        
        // Register projections for time-series if configured
        foreach (var projection in options.TimeSeriesProjections)
        {
            martenOpts.Projections.Add(projection, ProjectionLifecycle.Async);
        }
        
        // Add export state tracking document
        martenOpts.Schema.For<ExportCheckpoint>()
            .Index(x => x.DataType)
            .Index(x => x.Timestamp);
    }
}
```

### Scheduling Implementation

```csharp
// Wolverine message handlers for scheduling
public class ScheduledExportHandler
{
    private readonly IMessageBus _bus;
    private readonly AnalyticsOptions _options;
    private readonly ILogger<ScheduledExportHandler> _logger;
    
    public async Task Handle(InitializeAnalyticsSchedule command, IMessageContext context)
    {
        _logger.LogInformation("Initializing analytics export schedules");
        
        // Schedule recurring exports based on configuration
        foreach (var schedule in _options.Schedules)
        {
            var message = schedule.Type == ExportType.Full
                ? new RunFullExport { ScheduleName = schedule.Name }
                : new RunIncrementalExport { ScheduleName = schedule.Name };
            
            // Use Wolverine's scheduling with cron expression
            await context.ScheduleAsync(
                message, 
                schedule.GetNextOccurrence(),
                new DeliveryOptions { ScheduleDelay = schedule.InitialDelay });
        }
    }
    
    public async Task Handle(RunIncrementalExport command, IMessageContext context)
    {
        try
        {
            await ExecuteIncrementalExport(command);
            
            // Schedule next occurrence
            var schedule = _options.Schedules[command.ScheduleName];
            await context.ScheduleAsync(
                command,
                schedule.GetNextOccurrence());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Incremental export failed");
            
            // Retry with exponential backoff
            await context.RequeueAsync(new DeliveryOptions 
            { 
                ScheduleDelay = TimeSpan.FromMinutes(Math.Pow(2, context.Attempt)) 
            });
        }
    }
}

// Export command handler with performance optimizations
public class RunIncrementalExportHandler
{
    private readonly IExportStateTracker _stateTracker;
    private readonly IEventStreamExporter _eventExporter;
    private readonly IAggregateExporter _aggregateExporter;
    private readonly ITimeSeriesExporter _timeSeriesExporter;
    private readonly IMetrics _metrics;
    private readonly ILogger<RunIncrementalExportHandler> _logger;
    
    public async Task<ExportResult> Handle(RunIncrementalExport command)
    {
        using var activity = Activity.StartActivity("IncrementalExport");
        
        var schedule = _options.Schedules[command.ScheduleName];
        var checkpoint = await _stateTracker.GetLastCheckpoint(command.ScheduleName);
        
        var from = checkpoint?.Timestamp.Subtract(schedule.LookbackWindow) 
            ?? DateTime.UtcNow.Subtract(schedule.InitialLookback);
        var to = DateTime.UtcNow;
        
        // Export in parallel with circuit breaker
        var tasks = new List<Task<ComponentExportResult>>();
        
        if (schedule.IncludeEventStreams)
        {
            tasks.Add(ExportWithCircuitBreaker(
                () => _eventExporter.ExportIncremental(from, to, checkpoint?.EventSequence ?? 0),
                "EventStreams"));
        }
        
        if (schedule.IncludeAggregates)
        {
            tasks.Add(ExportWithCircuitBreaker(
                () => _aggregateExporter.ExportChanged(from, to),
                "Aggregates"));
        }
        
        if (schedule.IncludeTimeSeries)
        {
            tasks.Add(ExportWithCircuitBreaker(
                () => _timeSeriesExporter.ExportIncremental(from, to),
                "TimeSeries"));
        }
        
        var results = await Task.WhenAll(tasks);
        
        // Save checkpoint only if all exports succeeded
        if (results.All(r => r.Success))
        {
            await _stateTracker.SaveCheckpoint(new ExportCheckpoint
            {
                ScheduleName = command.ScheduleName,
                Timestamp = to,
                EventSequence = results.FirstOrDefault(r => r.Type == "EventStreams")?.LastSequence ?? 0,
                RecordCounts = results.ToDictionary(r => r.Type, r => r.RecordCount)
            });
        }
        
        return new ExportResult { Success = results.All(r => r.Success), Results = results };
    }
    
    private async Task<ComponentExportResult> ExportWithCircuitBreaker(
        Func<Task<ComponentExportResult>> exportFunc,
        string componentName)
    {
        return await _circuitBreaker.ExecuteAsync(
            async () => await exportFunc(),
            componentName);
    }
}
```

### Real-time Export Implementation

```csharp
public class AnalyticsEventInterceptor : IEventInterceptor
{
    private readonly IEventBuffer _buffer;
    private readonly IMetrics _metrics;
    
    public async Task<IEventStream> InterceptAsync(
        IEventStream stream, 
        CancellationToken cancellation)
    {
        // Non-blocking capture
        foreach (var @event in stream.Events)
        {
            if (!_buffer.TryAdd(new BufferedEvent
            {
                Event = @event,
                StreamId = stream.Id,
                StreamType = stream.AggregateType?.Name,
                Timestamp = DateTime.UtcNow
            }))
            {
                _metrics.IncrementCounter("analytics.buffer.dropped");
            }
        }
        
        return stream; // Pass through unchanged
    }
}

public class RealTimeExportService : BackgroundService
{
    private readonly IEventBuffer _buffer;
    private readonly IParquetWriter _writer;
    private readonly AnalyticsOptions _options;
    private readonly ILogger<RealTimeExportService> _logger;
    private readonly SemaphoreSlim _writeSemaphore;
    
    public RealTimeExportService()
    {
        // Limit concurrent writes for backpressure
        _writeSemaphore = new SemaphoreSlim(
            _options.RealTimeExport.MaxConcurrentWrites, 
            _options.RealTimeExport.MaxConcurrentWrites);
    }
    
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var flushTimer = new PeriodicTimer(_options.RealTimeExport.FlushInterval);
        var currentBatch = new List<BufferedEvent>();
        var batchStartTime = DateTime.UtcNow;
        
        while (!stoppingToken.IsCancellationRequested)
        {
            var shouldFlush = false;
            
            // Try to read from buffer
            if (_buffer.TryTake(out var @event, TimeSpan.FromMilliseconds(100)))
            {
                currentBatch.Add(@event);
                
                // Check if we should flush
                shouldFlush = ShouldFlush(currentBatch, batchStartTime);
            }
            
            // Check timer
            if (await flushTimer.WaitForNextTickAsync(stoppingToken))
            {
                shouldFlush = currentBatch.Any();
            }
            
            if (shouldFlush)
            {
                await FlushBatchWithBackpressure(currentBatch);
                currentBatch = new List<BufferedEvent>();
                batchStartTime = DateTime.UtcNow;
            }
        }
    }
    
    private bool ShouldFlush(List<BufferedEvent> batch, DateTime startTime)
    {
        return batch.Count >= _options.RealTimeExport.BatchSize ||
               EstimatedSize(batch) >= _options.RealTimeExport.OptimalFileSize ||
               DateTime.UtcNow - startTime >= _options.RealTimeExport.MaxBatchAge;
    }
    
    private async Task FlushBatchWithBackpressure(List<BufferedEvent> batch)
    {
        // Check system health
        if (!await _writeSemaphore.WaitAsync(0))
        {
            _logger.LogWarning("Write pipeline saturated, dropping batch of {Count} events", batch.Count);
            _metrics.IncrementCounter("analytics.realtime.dropped", batch.Count);
            return;
        }
        
        try
        {
            // Partition by type for optimal query performance
            var partitions = batch.GroupBy(e => new
            {
                Date = e.Timestamp.Date,
                Hour = e.Timestamp.Hour,
                EventType = e.Event.GetType().Name
            });
            
            var writeTasks = partitions.Select(partition =>
                WritePartitionWithDeduplication(partition.Key, partition.ToList()));
            
            await Task.WhenAll(writeTasks);
            
            _metrics.RecordHistogram("analytics.realtime.batch.size", batch.Count);
        }
        finally
        {
            _writeSemaphore.Release();
        }
    }
}
```

## Performance Optimizations

### 1. Write Amplification Mitigation

```csharp
public class OptimizedParquetWriter : IParquetWriter
{
    private readonly Dictionary<string, MemoryStream> _activeStreams = new();
    private readonly Dictionary<string, ParquetWriter> _activeWriters = new();
    private readonly int _optimalFileSize;
    
    public async Task WriteAsync<T>(IEnumerable<T> records, string partitionPath)
    {
        // Buffer in memory to avoid small writes
        if (!_activeStreams.TryGetValue(partitionPath, out var stream))
        {
            stream = new MemoryStream();
            _activeStreams[partitionPath] = stream;
            _activeWriters[partitionPath] = new ParquetWriter(GetSchema<T>(), stream);
        }
        
        var writer = _activeWriters[partitionPath];
        using var rowGroup = writer.CreateRowGroup();
        
        // Write in columnar format for better compression
        WriteColumnarData(rowGroup, records);
        
        // Only flush to storage when optimal
        if (stream.Length >= _optimalFileSize)
        {
            await FlushToStorage(partitionPath, stream);
            _activeStreams.Remove(partitionPath);
            _activeWriters.Remove(partitionPath);
        }
    }
    
    private void WriteColumnarData<T>(ParquetRowGroupWriter group, IEnumerable<T> records)
    {
        var properties = typeof(T).GetProperties();
        var recordList = records.ToList();
        
        foreach (var prop in properties)
        {
            var values = recordList.Select(r => prop.GetValue(r)).ToArray();
            group.WriteColumn(prop.Name, values);
        }
    }
}
```

### 2. Memory-Efficient Buffering

```csharp
public class ChannelEventBuffer : IEventBuffer
{
    private readonly Channel<BufferedEvent> _channel;
    private readonly IMetrics _metrics;
    
    public ChannelEventBuffer(AnalyticsOptions options)
    {
        _channel = Channel.CreateBounded<BufferedEvent>(new BoundedChannelOptions(options.RealTimeExport.BufferSize)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    }
    
    public bool TryAdd(BufferedEvent @event)
    {
        var added = _channel.Writer.TryWrite(@event);
        
        if (!added)
        {
            _metrics.IncrementCounter("analytics.buffer.full");
        }
        
        return added;
    }
    
    public async Task<IReadOnlyList<BufferedEvent>> TakeBatchAsync(
        int maxSize, 
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var batch = new List<BufferedEvent>(maxSize);
        var deadline = DateTime.UtcNow.Add(timeout);
        
        while (batch.Count < maxSize && DateTime.UtcNow < deadline)
        {
            if (_channel.Reader.TryRead(out var item))
            {
                batch.Add(item);
            }
            else
            {
                // Wait for more items or timeout
                var remainingTime = deadline - DateTime.UtcNow;
                if (remainingTime <= TimeSpan.Zero) break;
                
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(remainingTime);
                
                try
                {
                    if (await _channel.Reader.WaitToReadAsync(cts.Token))
                    {
                        continue;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        
        return batch;
    }
}
```

### 3. Intelligent Query Optimization

```csharp
public class QueryOptimizedExporter
{
    private readonly IDocumentStore _store;
    
    public async Task<IList<T>> ExportAggregatesEfficiently<T>(
        DateTime from,
        DateTime to,
        int batchSize = 10000) where T : class
    {
        using var session = _store.QuerySession();
        
        // Use compiled queries for performance
        var compiledQuery = session.Query<T>()
            .Where(x => x.LastModified >= from && x.LastModified < to)
            .OrderBy(x => x.Id)
            .Compile();
        
        var results = new List<T>();
        var lastId = Guid.Empty;
        
        // Page through results to avoid memory issues
        while (true)
        {
            var batch = await compiledQuery
                .Where(x => x.Id > lastId)
                .Take(batchSize)
                .ToListAsync();
            
            if (!batch.Any()) break;
            
            results.AddRange(batch);
            lastId = batch.Last().Id;
            
            // Yield to prevent blocking
            await Task.Yield();
        }
        
        return results;
    }
}
```

### 4. Deduplication Strategy

```csharp
public class DeduplicationService
{
    private readonly IMemoryCache _recentEventCache;
    
    public DeduplicationService()
    {
        _recentEventCache = new MemoryCache(new MemoryCacheOptions
        {
            SizeLimit = 100_000,
            CompactionPercentage = 0.25
        });
    }
    
    public async Task<IList<EventRecord>> DeduplicateEvents(
        IList<EventRecord> events,
        TimeSpan lookbackWindow)
    {
        var deduplicated = new List<EventRecord>();
        
        foreach (var @event in events)
        {
            var cacheKey = $"{@event.EventId}:{@event.Version}";
            
            if (!_recentEventCache.TryGetValue(cacheKey, out _))
            {
                deduplicated.Add(@event);
                
                _recentEventCache.Set(cacheKey, true, new MemoryCacheEntryOptions
                {
                    Size = 1,
                    SlidingExpiration = lookbackWindow
                });
            }
        }
        
        return deduplicated;
    }
}
```

## Configuration

### Fluent Configuration API

```csharp
public class AnalyticsOptionsBuilder
{
    private readonly AnalyticsOptions _options = new();
    
    public AnalyticsOptionsBuilder WithStorage(Action<StorageOptionsBuilder> configure)
    {
        var builder = new StorageOptionsBuilder();
        configure(builder);
        _options.Storage = builder.Build();
        return this;
    }
    
    public AnalyticsOptionsBuilder AddSchedule(
        string name, 
        Action<ScheduleBuilder> configure)
    {
        var builder = new ScheduleBuilder(name);
        configure(builder);
        _options.Schedules.Add(builder.Build());
        return this;
    }
    
    public AnalyticsOptionsBuilder IncludeAggregates<T1, T2, T3>()
        where T1 : class
        where T2 : class
        where T3 : class
    {
        _options.AggregateTypes.AddRange(new[] 
        { 
            typeof(T1), 
            typeof(T2), 
            typeof(T3) 
        });
        return this;
    }
    
    public AnalyticsOptionsBuilder EnableRealTimeExport(
        Action<RealTimeExportOptions> configure = null)
    {
        _options.EnableRealTimeExport = true;
        configure?.Invoke(_options.RealTimeExport);
        return this;
    }
}

public class ScheduleBuilder
{
    private readonly ExportSchedule _schedule;
    
    public ScheduleBuilder(string name)
    {
        _schedule = new ExportSchedule { Name = name };
    }
    
    public ScheduleBuilder AsIncremental()
    {
        _schedule.Type = ExportType.Incremental;
        return this;
    }
    
    public ScheduleBuilder AsFull()
    {
        _schedule.Type = ExportType.Full;
        return this;
    }
    
    public ScheduleBuilder Every(TimeSpan interval)
    {
        _schedule.Interval = interval;
        return this;
    }
    
    public ScheduleBuilder At(TimeOnly time)
    {
        _schedule.DailyAt = time;
        return this;
    }
    
    public ScheduleBuilder WithLookback(TimeSpan lookback)
    {
        _schedule.LookbackWindow = lookback;
        return this;
    }
}
```

### Configuration Options

```csharp
public class AnalyticsOptions
{
    // Storage configuration
    public StorageOptions Storage { get; set; }
    
    // Export schedules
    public List<ExportSchedule> Schedules { get; set; } = new();
    
    // Real-time export settings
    public bool EnableRealTimeExport { get; set; }
    public RealTimeExportOptions RealTimeExport { get; set; } = new();
    
    // Type configuration
    public List<Type> AggregateTypes { get; set; } = new();
    public List<Type> TimeSeriesProjections { get; set; } = new();
    public bool AutoDiscoverTypes { get; set; } = true;
    
    // Performance settings
    public PerformanceOptions Performance { get; set; } = new();
}

public class RealTimeExportOptions
{
    public int BufferSize { get; set; } = 10_000;
    public int BatchSize { get; set; } = 1_000;
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMinutes(1);
    public TimeSpan MaxBatchAge { get; set; } = TimeSpan.FromMinutes(2);
    public int OptimalFileSize { get; set; } = 50 * 1024 * 1024; // 50MB
    public int MaxConcurrentWrites { get; set; } = 3;
}

public class PerformanceOptions
{
    public int MaxParallelExports { get; set; } = 3;
    public int QueryBatchSize { get; set; } = 10_000;
    public bool EnableCircuitBreaker { get; set; } = true;
    public CircuitBreakerOptions CircuitBreaker { get; set; } = new();
    public bool EnableBackpressure { get; set; } = true;
    public BackpressureOptions Backpressure { get; set; } = new();
}

public class ExportSchedule
{
    public string Name { get; set; }
    public ExportType Type { get; set; }
    public TimeSpan? Interval { get; set; }
    public TimeOnly? DailyAt { get; set; }
    public DayOfWeek? WeeklyOn { get; set; }
    public int? MonthlyOnDay { get; set; }
    public TimeSpan LookbackWindow { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan InitialDelay { get; set; } = TimeSpan.Zero;
    public TimeSpan InitialLookback { get; set; } = TimeSpan.FromDays(1);
    
    // What to export
    public bool IncludeEventStreams { get; set; } = true;
    public bool IncludeAggregates { get; set; } = true;
    public bool IncludeTimeSeries { get; set; } = true;
    
    public DateTime GetNextOccurrence()
    {
        var now = DateTime.UtcNow;
        
        if (Interval.HasValue)
            return now.Add(Interval.Value);
            
        if (DailyAt.HasValue)
        {
            var next = now.Date.Add(DailyAt.Value.ToTimeSpan());
            return next > now ? next : next.AddDays(1);
        }
        
        if (WeeklyOn.HasValue)
        {
            var daysUntil = ((int)WeeklyOn.Value - (int)now.DayOfWeek + 7) % 7;
            return now.Date.AddDays(daysUntil == 0 ? 7 : daysUntil);
        }
        
        if (MonthlyOnDay.HasValue)
        {
            var next = new DateTime(now.Year, now.Month, MonthlyOnDay.Value);
            return next > now ? next : next.AddMonths(1);
        }
        
        throw new InvalidOperationException("No valid schedule configuration");
    }
}
```

## Usage Examples

### Basic Setup

```csharp
// Program.cs
var builder = WebApplication.CreateBuilder(args);

// Add Marten
builder.Services.AddMarten(opts =>
{
    opts.Connection(builder.Configuration.GetConnectionString("Postgres"));
    
    // Add analytics with defaults
    opts.AddAnalytics(analytics => analytics
        .WithStorage(storage => storage.UseS3("my-analytics-bucket"))
        .EnableRealTimeExport());
});

// Add Wolverine
builder.Services.AddWolverine(opts =>
{
    opts.UseAnalytics();
});

var app = builder.Build();

// Initialize analytics schedules on startup
await app.Services.GetRequiredService<IMessageBus>()
    .SendAsync(new InitializeAnalyticsSchedule());

app.Run();
```

### Advanced Configuration

```csharp
services.AddMarten(opts =>
{
    opts.Connection(connectionString);
    
    opts.AddAnalytics(analytics => analytics
        // Storage configuration
        .WithStorage(storage => storage
            .UseS3(s3 => s3
                .WithBucket("analytics-data-lake")
                .WithPrefix("marten-exports/")
                .WithRegion("us-east-1")))
        
        // Multiple schedules
        .AddSchedule("hourly-incremental", schedule => schedule
            .AsIncremental()
            .Every(TimeSpan.FromHours(1))
            .WithLookback(TimeSpan.FromHours(2))
            .IncludeEventStreams()
            .IncludeAggregates())
            
        .AddSchedule("daily-full", schedule => schedule
            .AsFull()
            .At(new TimeOnly(2, 0)) // 2 AM
            .IncludeAll())
            
        .AddSchedule("weekly-archive", schedule => schedule
            .AsFull()
            .WeeklyOn(DayOfWeek.Sunday)
            .At(new TimeOnly(3, 0)))
        
        // Type configuration
        .IncludeAggregates<Order, Customer, Product>()
        .IncludeTimeSeries<DailyOrderMetrics, HourlyRevenueMetrics>()
        
        // Real-time configuration
        .EnableRealTimeExport(realtime => realtime
            .WithBufferSize(50_000)
            .WithBatchSize(5_000)
            .WithFlushInterval(TimeSpan.FromSeconds(30)))
        
        // Performance tuning
        .WithPerformance(perf => perf
            .WithMaxParallelExports(5)
            .WithQueryBatchSize(25_000)
            .EnableCircuitBreaker()
            .EnableBackpressure()));
});
```

### Custom Time-Series Projection

```csharp
// Define custom projection
public class RevenueMetricsProjection : MultiStreamProjection<DailyRevenueMetrics, string>
{
    public RevenueMetricsProjection()
    {
        Identity<OrderPlaced>(e => e.Timestamp.ToString("yyyy-MM-dd"));
        Identity<OrderRefunded>(e => e.Timestamp.ToString("yyyy-MM-dd"));
        
        ProjectEvent<OrderPlaced>((metrics, @event) =>
        {
            metrics.Date = @event.Timestamp.Date;
            metrics.OrderCount++;
            metrics.TotalRevenue += @event.Amount;
            metrics.LastModified = @event.Timestamp;
        });
        
        ProjectEvent<OrderRefunded>((metrics, @event) =>
        {
            metrics.RefundCount++;
            metrics.TotalRefunds += @event.Amount;
            metrics.LastModified = @event.Timestamp;
        });
    }
}

// Register with analytics
opts.AddAnalytics(analytics => analytics
    .AddTimeSeriesProjection<RevenueMetricsProjection>());
```

### Manual Export Trigger

```csharp
// Trigger export manually
public class AdminController : ControllerBase
{
    private readonly IMessageBus _bus;
    
    [HttpPost("analytics/export/{scheduleName}")]
    public async Task<IActionResult> TriggerExport(string scheduleName)
    {
        await _bus.SendAsync(new RunIncrementalExport 
        { 
            ScheduleName = scheduleName,
            TriggeredManually = true 
        });
        
        return Accepted();
    }
}
```

## Deployment Guide

### Docker Support

```dockerfile
# Your application dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app

# Copy and restore
COPY *.csproj .
RUN dotnet restore

# Copy and build
COPY . .
RUN dotnet publish -c Release -o out

# Runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/out .

# Analytics requires temp storage for buffering
VOLUME ["/tmp/analytics-buffer"]

ENTRYPOINT ["dotnet", "YourApp.dll"]
```

### Environment Variables

```yaml
# docker-compose.yml
services:
  app:
    image: yourapp:latest
    environment:
      # Database
      - ConnectionStrings__Marten=Host=postgres;Database=events
      
      # Analytics Storage
      - Analytics__Storage__Provider=S3
      - Analytics__Storage__S3__Bucket=analytics-bucket
      - Analytics__Storage__S3__Region=us-east-1
      
      # Performance tuning
      - Analytics__RealTimeExport__BufferSize=50000
      - Analytics__RealTimeExport__FlushInterval=00:00:30
      - Analytics__Performance__MaxParallelExports=5
      
    volumes:
      - analytics-buffer:/tmp/analytics-buffer
```

### Kubernetes Configuration

```yaml
apiVersion: v1
kind: ConfigMap
metadata:
  name: analytics-config
data:
  analytics.json: |
    {
      "Analytics": {
        "Schedules": [
          {
            "Name": "production-incremental",
            "Type": "Incremental",
            "Interval": "00:05:00",
            "LookbackWindow": "00:10:00"
          },
          {
            "Name": "production-daily",
            "Type": "Full",
            "DailyAt": "02:00:00"
          }
        ],
        "RealTimeExport": {
          "BufferSize": 100000,
          "MaxConcurrentWrites": 5
        }
      }
    }
---
apiVersion: apps/v1
kind: Deployment
metadata:
  name: app-with-analytics
spec:
  template:
    spec:
      containers:
      - name: app
        image: yourapp:latest
        volumeMounts:
        - name: config
          mountPath: /app/config
        - name: buffer
          mountPath: /tmp/analytics-buffer
        resources:
          requests:
            memory: "512Mi"
            cpu: "500m"
          limits:
            memory: "2Gi"
            cpu: "2000m"
      volumes:
      - name: config
        configMap:
          name: analytics-config
      - name: buffer
        emptyDir:
          sizeLimit: 10Gi
```

## Monitoring & Operations

### Health Checks

```csharp
public class AnalyticsHealthCheck : IHealthCheck
{
    private readonly IExportStateTracker _stateTracker;
    private readonly IEventBuffer _buffer;
    private readonly IStorageProvider _storage;
    
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, object>();
        
        // Check last export times
        foreach (var schedule in _options.Schedules)
        {
            var checkpoint = await _stateTracker.GetLastCheckpoint(schedule.Name);
            var timeSinceLastExport = DateTime.UtcNow - (checkpoint?.Timestamp ?? DateTime.MinValue);
            
            data[$"schedule.{schedule.Name}.last_export"] = checkpoint?.Timestamp.ToString("O") ?? "never";
            data[$"schedule.{schedule.Name}.minutes_since_export"] = timeSinceLastExport.TotalMinutes;
            
            if (timeSinceLastExport > schedule.Interval * 2)
            {
                return HealthCheckResult.Unhealthy(
                    $"Schedule {schedule.Name} hasn't run in {timeSinceLastExport.TotalHours:F1} hours");
            }
        }
        
        // Check buffer health
        data["buffer.count"] = _buffer.Count;
        data["buffer.capacity"] = _buffer.Capacity;
        data["buffer.utilization"] = (double)_buffer.Count / _buffer.Capacity;
        
        // Check storage connectivity
        var storageHealthy = await _storage.CheckHealthAsync();
        data["storage.healthy"] = storageHealthy;
        
        if (!storageHealthy)
        {
            return HealthCheckResult.Unhealthy("Storage provider is not accessible");
        }
        
        return HealthCheckResult.Healthy("Analytics pipeline is healthy", data);
    }
}

// Register health check
services.AddHealthChecks()
    .AddTypeActivatedCheck<AnalyticsHealthCheck>("analytics");
```

### Metrics

```csharp
public class AnalyticsMetrics
{
    private readonly IMeterFactory _meterFactory;
    private readonly Meter _meter;
    
    // Counters
    private readonly Counter<long> _eventsExported;
    private readonly Counter<long> _exportErrors;
    private readonly Counter<long> _eventsDropped;
    
    // Histograms
    private readonly Histogram<double> _exportDuration;
    private readonly Histogram<long> _batchSize;
    private readonly Histogram<long> _fileSize;
    
    // Gauges
    private readonly ObservableGauge<int> _bufferUtilization;
    private readonly ObservableGauge<double> _writeAmplification;
    
    public AnalyticsMetrics(IMeterFactory meterFactory, IEventBuffer buffer)
    {
        _meterFactory = meterFactory;
        _meter = _meterFactory.Create("Critter.Analytics");
        
        // Initialize instruments
        _eventsExported = _meter.CreateCounter<long>(
            "analytics.events.exported",
            "events",
            "Total number of events exported");
            
        _exportErrors = _meter.CreateCounter<long>(
            "analytics.export.errors",
            "errors",
            "Total number of export errors");
            
        _exportDuration = _meter.CreateHistogram<double>(
            "analytics.export.duration",
            "seconds",
            "Duration of export operations");
            
        _bufferUtilization = _meter.CreateObservableGauge<int>(
            "analytics.buffer.utilization",
            () => (int)((double)buffer.Count / buffer.Capacity * 100),
            "%",
            "Buffer utilization percentage");
    }
    
    public void RecordExport(string exportType, int recordCount, TimeSpan duration, bool success)
    {
        var tags = new TagList
        {
            { "export_type", exportType },
            { "success", success }
        };
        
        if (success)
        {
            _eventsExported.Add(recordCount, tags);
            _exportDuration.Record(duration.TotalSeconds, tags);
        }
        else
        {
            _exportErrors.Add(1, tags);
        }
    }
}
```

### Logging

```csharp
public static class LoggerExtensions
{
    private static readonly Action<ILogger, string, int, double, Exception> _exportCompleted =
        LoggerMessage.Define<string, int, double>(
            LogLevel.Information,
            new EventId(1001, "ExportCompleted"),
            "Export {ExportType} completed: {RecordCount} records in {Duration}s");
    
    private static readonly Action<ILogger, string, string, Exception> _exportFailed =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            new EventId(1002, "ExportFailed"),
            "Export {ExportType} failed: {ErrorMessage}");
    
    public static void ExportCompleted(
        this ILogger logger, 
        string exportType, 
        int recordCount, 
        TimeSpan duration)
    {
        _exportCompleted(logger, exportType, recordCount, duration.TotalSeconds, null);
    }
    
    public static void ExportFailed(
        this ILogger logger,
        string exportType,
        Exception exception)
    {
        _exportFailed(logger, exportType, exception.Message, exception);
    }
}
```

## API Reference

### Core Interfaces

```csharp
public interface IEventStreamExporter
{
    Task<ComponentExportResult> ExportFull(DateTime from, DateTime to);
    Task<ComponentExportResult> ExportIncremental(DateTime from, DateTime to, long fromSequence);
}

public interface IAggregateExporter
{
    Task<ComponentExportResult> ExportSnapshots<T>() where T : class;
    Task<ComponentExportResult> ExportChanged<T>(DateTime from, DateTime to) where T : class;
}

public interface ITimeSeriesExporter
{
    Task<ComponentExportResult> ExportMetrics<T>(DateTime from, DateTime to) where T : class;
}

public interface IExportStateTracker
{
    Task<ExportCheckpoint> GetLastCheckpoint(string scheduleName);
    Task SaveCheckpoint(ExportCheckpoint checkpoint);
    Task<IReadOnlyList<ExportCheckpoint>> GetHistory(string scheduleName, int count = 10);
}

public interface IStorageProvider
{
    Task<string> WriteAsync(Stream data, string path);
    Task<Stream> ReadAsync(string path);
    Task<bool> ExistsAsync(string path);
    Task DeleteAsync(string path);
    Task<bool> CheckHealthAsync();
}

public interface IEventBuffer
{
    int Count { get; }
    int Capacity { get; }
    bool TryAdd(BufferedEvent @event);
    Task<IReadOnlyList<BufferedEvent>> TakeBatchAsync(int maxSize, TimeSpan timeout, CancellationToken cancellationToken);
}
```

### Extension Points

```csharp
// Custom storage provider
public class CustomStorageProvider : IStorageProvider
{
    // Implementation
}

// Custom partitioning strategy
public class CustomPartitionStrategy : IPartitionStrategy
{
    public string GetPartitionPath(IEvent @event)
    {
        // Custom logic
    }
}

// Custom export format
public class CustomFormatExporter : IFormatExporter
{
    public async Task ExportAsync<T>(IEnumerable<T> data, Stream output)
    {
        // Custom serialization
    }
}
```

## Troubleshooting

### Common Issues

1. **High Memory Usage**
   - Reduce `BufferSize` in real-time export settings
   - Decrease `QueryBatchSize` in performance options
   - Enable backpressure protection

2. **Slow Exports**
   - Increase `MaxParallelExports`
   - Optimize partition strategy to reduce file count
   - Enable query compilation

3. **Missing Data**
   - Check export checkpoints
   - Verify lookback window configuration
   - Review circuit breaker status

4. **Storage Errors**
   - Verify storage credentials
   - Check network connectivity
   - Review storage provider health checks

## License

This library is licensed under the MIT License. See LICENSE file for details.