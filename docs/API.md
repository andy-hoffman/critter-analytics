# Critter Analytics API Reference

## Table of Contents
- [Configuration API](#configuration-api)
- [Core Interfaces](#core-interfaces)
- [Message Handlers](#message-handlers)
- [Storage Providers](#storage-providers)
- [Monitoring APIs](#monitoring-apis)
- [Extension Points](#extension-points)

## Configuration API

### ServiceCollectionExtensions

#### AddCritterAnalytics
Registers Critter Analytics services with dependency injection.

```csharp
public static IServiceCollection AddCritterAnalytics(
    this IServiceCollection services,
    Action<AnalyticsOptionsBuilder> configure)
```

**Example:**
```csharp
services.AddCritterAnalytics(config =>
{
    config.UseS3Storage("bucket", "prefix/")
          .EnableRealTimeExport()
          .ExportAggregates<Order, Customer>();
});
```

### AnalyticsOptionsBuilder

Main configuration builder for analytics options.

#### Methods

##### UseS3Storage
```csharp
public AnalyticsOptionsBuilder UseS3Storage(Action<S3StorageOptions> configure)
```

##### UseAzureStorage
```csharp
public AnalyticsOptionsBuilder UseAzureStorage(Action<AzureStorageOptions> configure)
```

##### UseLocalStorage
```csharp
public AnalyticsOptionsBuilder UseLocalStorage(string path)
```

##### EnableRealTimeExport
```csharp
public AnalyticsOptionsBuilder EnableRealTimeExport(Action<RealTimeExportOptions> configure = null)
```

##### ExportAggregates
```csharp
public AnalyticsOptionsBuilder ExportAggregates<T1, T2, ...>() where T : class
```

##### ExportEvents
```csharp
public AnalyticsOptionsBuilder ExportEvents<T1, T2, ...>() where T : class
```

##### ExportAll
```csharp
public AnalyticsOptionsBuilder ExportAll()
```

##### WithEventFilter
```csharp
public AnalyticsOptionsBuilder WithEventFilter(Func<IEvent, bool> filter)
```

##### AddSchedule
```csharp
public AnalyticsOptionsBuilder AddSchedule(string name, Action<ScheduleBuilder> configure)
```

##### Performance
```csharp
public AnalyticsOptionsBuilder Performance(Action<PerformanceOptions> configure)
```

### RealTimeExportOptions

Configuration for real-time export behavior.

```csharp
public class RealTimeExportOptions
{
    public int BufferSize { get; set; } = 10_000;
    public int BatchSize { get; set; } = 1_000;
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMinutes(1);
    public int MaxConcurrentWrites { get; set; } = 3;
    public BufferFullStrategy BufferFullStrategy { get; set; } = BufferFullStrategy.Wait;
}
```

### ScheduleBuilder

Fluent builder for export schedules.

```csharp
public class ScheduleBuilder
{
    public ScheduleBuilder Full();
    public ScheduleBuilder Incremental();
    public ScheduleBuilder Every(TimeSpan interval);
    public ScheduleBuilder DailyAt(TimeOnly time);
    public ScheduleBuilder WithLookback(TimeSpan lookback);
    public ScheduleBuilder WithTimeout(TimeSpan timeout);
}
```

## Core Interfaces

### IEventBuffer

Interface for buffering events before export.

```csharp
public interface IEventBuffer
{
    Task<bool> TryWriteAsync(BufferedEvent bufferedEvent, CancellationToken ct = default);
    Task<IReadOnlyList<BufferedEvent>> ReadBatchAsync(int batchSize, TimeSpan timeout, CancellationToken ct = default);
    int Count { get; }
    int Capacity { get; }
    double UtilizationPercent { get; }
}
```

### IStorageProvider

Abstract storage interface for various cloud providers.

```csharp
public interface IStorageProvider
{
    Task<string> UploadAsync(Stream data, string path, Dictionary<string, string> metadata = null, CancellationToken ct = default);
    Task<Stream> DownloadAsync(string path, CancellationToken ct = default);
    Task<bool> ExistsAsync(string path, CancellationToken ct = default);
    Task DeleteAsync(string path, CancellationToken ct = default);
    Task<IEnumerable<string>> ListAsync(string prefix, CancellationToken ct = default);
}
```

### IExportStateTracker

Tracks export progress and checkpoints.

```csharp
public interface IExportStateTracker
{
    Task<ExportCheckpoint?> GetCheckpointAsync(string exportName, CancellationToken ct = default);
    Task SaveCheckpointAsync(ExportCheckpoint checkpoint, CancellationToken ct = default);
    Task<IEnumerable<ExportCheckpoint>> GetAllCheckpointsAsync(CancellationToken ct = default);
    Task DeleteCheckpointAsync(string exportName, CancellationToken ct = default);
}
```

### IEventStreamExporter

Exports event streams to storage.

```csharp
public interface IEventStreamExporter
{
    Task<ExportResult> ExportEventsAsync(
        DateTime since,
        DateTime until,
        ExportType exportType,
        CancellationToken ct = default);
}
```

### IAggregateExporter

Exports aggregate snapshots.

```csharp
public interface IAggregateExporter<T> where T : class
{
    Task<ExportResult> ExportSnapshotsAsync(
        DateTime asOf,
        CancellationToken ct = default);
}
```

### ITimeSeriesExporter

Exports time-series data.

```csharp
public interface ITimeSeriesExporter
{
    Task<ExportResult> ExportTimeSeriesAsync(
        string metric,
        DateTime since,
        DateTime until,
        TimeSpan granularity,
        CancellationToken ct = default);
}
```

## Message Handlers

### Commands

#### RunIncrementalExport
Triggers an incremental export.

```csharp
public record RunIncrementalExport
{
    public string ScheduleName { get; init; }
    public DateTime? Since { get; init; }
    public DateTime? Until { get; init; }
}
```

#### RunFullExport
Triggers a full export.

```csharp
public record RunFullExport
{
    public string ScheduleName { get; init; }
    public DateTime? AsOf { get; init; }
}
```

#### ProcessExportBatch
Processes a batch of buffered events.

```csharp
public record ProcessExportBatch
{
    public Guid BatchId { get; init; }
    public int BatchSize { get; init; }
    public string TargetPath { get; init; }
}
```

### Events

#### ExportCompleted
Published when an export completes successfully.

```csharp
public record ExportCompleted
{
    public Guid ExportId { get; init; }
    public string ScheduleName { get; init; }
    public ExportType Type { get; init; }
    public int RecordsExported { get; init; }
    public long BytesWritten { get; init; }
    public TimeSpan Duration { get; init; }
}
```

#### ExportFailed
Published when an export fails.

```csharp
public record ExportFailed
{
    public Guid ExportId { get; init; }
    public string ScheduleName { get; init; }
    public string Error { get; init; }
    public string StackTrace { get; init; }
}
```

## Storage Providers

### S3StorageProvider

AWS S3 implementation of IStorageProvider.

```csharp
public class S3StorageProvider : IStorageProvider
{
    public S3StorageProvider(S3StorageOptions options);
}

public class S3StorageOptions
{
    public string BucketName { get; set; }
    public string Prefix { get; set; }
    public RegionEndpoint Region { get; set; }
    public bool UseServerSideEncryption { get; set; }
    public S3StorageClass StorageClass { get; set; }
}
```

### AzureStorageProvider

Azure Blob Storage implementation.

```csharp
public class AzureStorageProvider : IStorageProvider
{
    public AzureStorageProvider(AzureStorageOptions options);
}

public class AzureStorageOptions
{
    public string ConnectionString { get; set; }
    public string ContainerName { get; set; }
    public string Prefix { get; set; }
    public BlobAccessTier AccessTier { get; set; }
}
```

### LocalFileStorageProvider

Local filesystem implementation for development.

```csharp
public class LocalFileStorageProvider : IStorageProvider
{
    public LocalFileStorageProvider(string basePath);
}
```

## Monitoring APIs

### IAnalyticsMetrics

Interface for metrics collection.

```csharp
public interface IAnalyticsMetrics
{
    void RecordEventBuffered(string eventType);
    void RecordEventDropped(string reason);
    void RecordExportDuration(ExportType type, TimeSpan duration);
    void RecordExportRecords(ExportType type, int count);
    void RecordExportBytes(string storage, long bytes);
    void RecordError(string component, string error);
}
```

### AnalyticsHealthCheck

Health check implementation for ASP.NET Core.

```csharp
public class AnalyticsHealthCheck : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken ct = default);
}
```

### Metrics Exposed

| Metric Name | Type | Description |
|------------|------|-------------|
| `critter_buffer_size` | Gauge | Current buffer size |
| `critter_buffer_utilization_percent` | Gauge | Buffer utilization percentage |
| `critter_events_buffered_total` | Counter | Total events buffered |
| `critter_events_dropped_total` | Counter | Total events dropped |
| `critter_export_duration_seconds` | Histogram | Export operation duration |
| `critter_export_records_total` | Counter | Total records exported |
| `critter_export_bytes_total` | Counter | Total bytes exported |
| `critter_errors_total` | Counter | Total errors by component |

## Extension Points

### Custom Exporter

Implement a custom exporter for specialized formats.

```csharp
public interface ICustomExporter
{
    string Format { get; }
    Task<ExportResult> ExportAsync(
        IEnumerable<object> data,
        ExportContext context,
        CancellationToken ct = default);
}

// Registration
config.AddCustomExporter<MyCustomExporter>();
```

### Event Transformer

Transform events before export.

```csharp
public interface IEventTransformer
{
    int Priority { get; }
    Task<object> TransformAsync(
        object event,
        TransformContext context);
}

// Registration
config.AddTransformer<PiiRedactor>();
config.AddTransformer<SchemaValidator>();
```

### Custom Partitioner

Define custom partitioning strategies.

```csharp
public interface IPartitionStrategy
{
    string GetPartitionPath(
        object record,
        PartitionContext context);
}

// Registration
config.UsePartitioning<TenantPartitionStrategy>();
```

### Buffer Strategy

Implement custom buffer overflow strategies.

```csharp
public interface IBufferFullStrategy
{
    Task<bool> HandleFullBufferAsync(
        BufferedEvent newEvent,
        IEventBuffer buffer);
}

// Registration
config.UseBufferStrategy<PriorityDropStrategy>();
```

## Advanced Usage

### Saga Pattern for Long-Running Exports

```csharp
public class ExportSaga : Saga<ExportSagaState>
{
    public static ExportSagaState Start(RunFullExport command) => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = DateTime.UtcNow,
        Status = "Started"
    };
    
    public void Handle(ExportChunkCompleted @event, ExportSagaState state)
    {
        state.ChunksCompleted++;
        if (state.ChunksCompleted >= state.TotalChunks)
        {
            MarkAsComplete();
        }
    }
}
```

### Custom Storage Provider

```csharp
public class MinioStorageProvider : BaseStorageProvider
{
    protected override async Task<string> UploadCoreAsync(
        Stream data,
        string path,
        Dictionary<string, string> metadata)
    {
        // MinIO-specific implementation
    }
}

// Registration
config.UseCustomStorage<MinioStorageProvider>(options =>
{
    options.Endpoint = "minio.local:9000";
    options.AccessKey = "minioadmin";
});
```

### Batch Processing Optimization

```csharp
config.Performance(perf =>
{
    // Adaptive batching
    perf.EnableAdaptiveBatching(adaptive =>
    {
        adaptive.MinBatchSize = 100;
        adaptive.MaxBatchSize = 10_000;
        adaptive.TargetLatencyMs = 500;
    });
    
    // Memory management
    perf.MemoryOptions(mem =>
    {
        mem.MaxMemoryUsageMB = 1024;
        mem.EnableMemoryPressureDetection = true;
        mem.GCMode = GCMode.Workstation;
    });
});
```

## Error Handling

### Retry Policies

```csharp
config.WithRetryPolicy(retry =>
{
    retry.MaxAttempts = 3;
    retry.InitialDelayMs = 1000;
    retry.BackoffMultiplier = 2;
    retry.MaxDelayMs = 30000;
    retry.Jitter = true;
});
```

### Circuit Breaker

```csharp
config.WithCircuitBreaker(cb =>
{
    cb.FailureThreshold = 5;
    cb.SamplingDuration = TimeSpan.FromMinutes(1);
    cb.MinimumThroughput = 10;
    cb.BreakDuration = TimeSpan.FromMinutes(5);
});
```

### Dead Letter Queue

```csharp
config.WithDeadLetterQueue(dlq =>
{
    dlq.MaxRetries = 5;
    dlq.StoragePath = "exports/failed/";
    dlq.RetentionDays = 30;
});
```

## Performance Tuning

### Parquet Options

```csharp
config.ParquetOptions(parquet =>
{
    parquet.CompressionLevel = CompressionLevel.Snappy;
    parquet.RowGroupSize = 100_000;
    parquet.DataPageSize = 1024 * 1024; // 1MB
    parquet.DictionaryPageSize = 1024 * 1024; // 1MB
    parquet.WriteBatchSize = 1000;
});
```

### Concurrency Control

```csharp
config.Concurrency(concurrent =>
{
    concurrent.MaxConcurrentExports = 3;
    concurrent.MaxConcurrentWrites = 5;
    concurrent.MaxConcurrentReads = 10;
    concurrent.UseAsyncSemaphore = true;
});
```