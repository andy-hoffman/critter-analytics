# Architecture Overview

## Table of Contents
- [Core Principles](#core-principles)
- [Wolverine-Native Design](#wolverine-native-design)
- [Component Architecture](#component-architecture)
- [Data Flow](#data-flow)
- [Scaling Architecture](#scaling-architecture)
- [Error Handling](#error-handling)
- [Performance Optimizations](#performance-optimizations)

## Core Principles

The Critter Analytics library is built on these fundamental principles:

1. **No Task.Run** - All async operations use Wolverine side effects and native patterns
2. **Non-blocking** - Event capture never blocks the main application flow
3. **Durable** - Message-based processing ensures no data loss
4. **Observable** - Comprehensive metrics and tracing throughout
5. **Scalable** - From single instance to Kubernetes at scale

## Wolverine-Native Design

### Why We Eliminated Task.Run

The original implementation used `Task.Run` for background processing:

```csharp
// ❌ OLD: Anti-pattern that causes problems
_ = Task.Run(async () => await HandleCaptureTaskAsync(captureTask), CancellationToken.None);
```

**Problems with Task.Run:**
- Steals threads from the ASP.NET thread pool
- No retry or error recovery
- No backpressure handling
- Difficult to monitor and debug
- Can cause thread starvation under load

### The Wolverine-Native Solution

We replaced Task.Run with three key patterns:

#### 1. Side Effects for Event Capture

```csharp
// ✅ NEW: Side effects run outside the main transaction
public record AnalyticsEventCaptureSideEffect(
    object Event,
    Guid StreamId,
    string? StreamType,
    DateTime Timestamp)
{
    public async Task ExecuteAsync(IEventBuffer buffer, IAnalyticsMetrics metrics)
    {
        // Non-blocking capture with proper error handling
        var bufferedEvent = new BufferedEvent { /* ... */ };
        
        if (!buffer.TryAdd(bufferedEvent))
        {
            metrics.IncrementCounter("analytics.events.dropped");
        }
    }
}
```

**Benefits:**
- Runs after transaction commits
- Doesn't block event processing
- Automatic retry on failure
- Integrated with Wolverine's error policies

#### 2. Message Handlers for Background Processing

```csharp
// ✅ NEW: Durable message processing
public class AnalyticsMessageHandlers
{
    public async Task<EventBatchProcessResult> Handle(ProcessBufferedEvents command)
    {
        // Take batch from buffer
        var events = await _eventBuffer.TakeBatchAsync(
            _options.BatchSize,
            _options.FlushInterval);
        
        // Process with proper error handling
        foreach (var partition in GroupEventsByPartition(events))
        {
            await WritePartitionAsync(partition.Key, partition.Value);
        }
    }
}
```

**Benefits:**
- Durable messaging ensures delivery
- Configurable retry policies
- Circuit breaker protection
- Parallel processing support

#### 3. Marten Projections for Triggers

```csharp
// ✅ NEW: Event-driven export triggering
public class AnalyticsExportTriggerProjection : MultiStreamProjection<AnalyticsExportCheckpoint, string>
{
    public AnalyticsExportTriggerProjection()
    {
        Identity<IEvent>(e => e.Timestamp.ToString("yyyy-MM-dd"));
        
        Project<IEvent>((checkpoint, @event) =>
        {
            checkpoint.EventCount++;
            
            // Trigger export at thresholds
            if (checkpoint.EventCount % 1000 == 0)
            {
                checkpoint.ShouldTriggerIncrementalExport = true;
            }
        });
    }
}
```

**Benefits:**
- Automatic triggering based on volume
- Ordered event processing
- Resilient to failures
- Integrated with async daemon

## Component Architecture

### High-Level Architecture

```mermaid
graph TB
    subgraph "Application Layer"
        A[Command Handlers] --> B[Wolverine Side Effects]
        C[Event Store] --> D[Marten Projections]
    end
    
    subgraph "Analytics Pipeline"
        B --> E[Channel Buffer]
        D --> F[Export Triggers]
        E --> G[Message Bus]
        F --> G
        G --> H[Message Handlers]
    end
    
    subgraph "Export Layer"
        H --> I[Parquet Writer]
        I --> J[Storage Provider]
        J --> K[Cloud Storage]
    end
    
    subgraph "Monitoring"
        L[Metrics Collector]
        M[Health Checks]
        N[OpenTelemetry]
    end
    
    E -.-> L
    H -.-> L
    J -.-> L
    H -.-> N
```

### Core Components

#### 1. Event Capture Layer

**AnalyticsEventCaptureSideEffect**
- Captures events after transaction commit
- Enriches with metadata (correlation ID, causation ID)
- Non-blocking buffer addition

**AnalyticsBatchTriggerSideEffect**
- Monitors buffer thresholds
- Triggers batch processing
- Manages flush intervals

#### 2. Buffering Layer

**ChannelEventBuffer**
- High-performance System.Threading.Channels
- Configurable capacity (default: 10,000)
- Backpressure with `BoundedChannelFullMode.DropWrite`
- Metrics for utilization and drop rates

```csharp
var channelOptions = new BoundedChannelOptions(capacity)
{
    FullMode = BoundedChannelFullMode.DropWrite, // Never block producers
    SingleReader = false,  // Multiple workers can read
    SingleWriter = false,  // Multiple sources can write
    AllowSynchronousContinuations = false // Don't block I/O threads
};
```

#### 3. Processing Layer

**AnalyticsMessageHandlers**
- Processes buffered events in batches
- Groups by partition for optimal storage
- Handles retries and circuit breaking

**Message Routing Configuration**
```csharp
wolverineOptions.PublishMessage<ProcessBufferedEvents>()
    .ToLocalQueue("analytics-batch-processing")
    .ConfigureDelivery(delivery =>
    {
        delivery.MaximumParallelMessages(2); // Controlled concurrency
        delivery.MaximumAttempts(3);
    });
```

#### 4. Export Layer

**Event Stream Exporter**
- Exports raw events with full history
- Partitioned by date/hour/type
- Includes all metadata

**Aggregate Exporter**
- Current state snapshots
- Version tracking
- Type-specific exports

**Time Series Exporter**
- Pre-aggregated metrics
- Configurable windows
- Custom projections

## Data Flow

### Real-time Event Flow

```mermaid
sequenceDiagram
    participant App as Application
    participant SE as Side Effect
    participant Buffer as Channel Buffer
    participant MB as Message Bus
    participant Handler as Message Handler
    participant Storage as Cloud Storage
    
    App->>SE: Event Committed
    SE->>Buffer: TryAdd(BufferedEvent)
    
    alt Buffer Full
        Buffer-->>SE: false (dropped)
        SE->>Metrics: Increment dropped counter
    else Buffer Has Space
        Buffer-->>SE: true (added)
        SE->>Metrics: Increment added counter
    end
    
    alt Threshold Reached
        SE->>MB: PublishAsync(ProcessBufferedEvents)
        MB->>Handler: Handle(ProcessBufferedEvents)
        Handler->>Buffer: TakeBatchAsync()
        Buffer-->>Handler: Events[]
        Handler->>Storage: WritePartitionAsync()
        Storage-->>Handler: Success
        Handler->>Metrics: Record batch metrics
    end
```

### Projection-Triggered Export Flow

```mermaid
sequenceDiagram
    participant ES as Event Store
    participant Proj as Projection
    participant CP as Checkpoint
    participant MB as Message Bus
    participant Handler as Export Handler
    participant Storage as Cloud Storage
    
    ES->>Proj: New Event
    Proj->>CP: Update Checkpoint
    
    alt Threshold Reached
        CP->>CP: Set ShouldTriggerExport = true
        Proj->>MB: PublishAsync(TriggerIncrementalExport)
        MB->>Handler: Handle(TriggerIncrementalExport)
        Handler->>Storage: ExportIncremental()
        Storage-->>Handler: Success
        Handler->>CP: MarkExportCompleted()
    end
```

## Scaling Architecture

### Deployment Options

#### 1. Single Instance (Development)

```yaml
Deployment:
  Replicas: 1
  Resources:
    Memory: 256Mi
    CPU: 100m
```

#### 2. Multi-Instance (Production)

```yaml
Deployment:
  Replicas: 3-10 (auto-scaled)
  Resources:
    Memory: 1Gi
    CPU: 500m
  Scaling:
    - Based on queue depth
    - Based on buffer utilization
    - Time-based patterns
```

#### 3. Kubernetes CronJobs (Large Scale)

```yaml
CronJobs:
  - Daily full exports
  - Hourly incremental exports
  - On-demand batch processing
Resources:
  Memory: 4Gi (full export)
  CPU: 2 cores
```

### KEDA Auto-scaling

The system scales based on multiple triggers:

```yaml
triggers:
  - type: postgresql
    query: SELECT COUNT(*) FROM wolverine_inbox WHERE status = 'Incoming'
    targetValue: "5"
    
  - type: prometheus
    metricName: analytics_buffer_utilization_percent
    threshold: "75"
    
  - type: cron
    start: "0 8 * * 1-5"
    end: "0 18 * * 1-5"
    desiredReplicas: "3"
```

## Error Handling

### Circuit Breaker Pattern

```csharp
public class CircuitBreaker
{
    private volatile bool _open = false;
    private int _consecutiveErrors = 0;
    private readonly int _threshold = 5;
    
    public async Task<T> ExecuteAsync<T>(Func<Task<T>> operation)
    {
        if (_open && !ShouldAttemptReset())
            throw new CircuitBreakerOpenException();
            
        try
        {
            var result = await operation();
            _consecutiveErrors = 0;
            _open = false;
            return result;
        }
        catch
        {
            _consecutiveErrors++;
            if (_consecutiveErrors >= _threshold)
                _open = true;
            throw;
        }
    }
}
```

### Retry Policies

```csharp
wolverineOptions.Policies.OnException<PartitionWriteException>()
    .RetryWithCooldown(
        50.Milliseconds(),   // First retry
        100.Milliseconds(),  // Second retry
        250.Milliseconds())  // Third retry
    .Then.MoveToErrorQueue();
```

### Dead Letter Queue

Failed messages are moved to error queue after retries:
- Preserved for investigation
- Can be reprocessed manually
- Alerts triggered on DLQ messages

## Performance Optimizations

### 1. Channel Buffer Optimizations

```csharp
// Immediate return for available events (low latency)
if (batch.Count >= Math.Min(optimalBatchSize / 4, 100))
{
    return batch; // Return immediately
}

// Only wait if buffer is nearly empty
if (batch.Count == 0)
{
    await _reader.WaitToReadAsync(timeout);
}
```

### 2. Partition Strategy

Events are partitioned for optimal query performance:
```
/year/month/day/hour/stream_type/file.parquet
```

Example:
```
/2024/01/15/14/Order/events_20240115140000_abc123.parquet
```

### 3. Write Amplification Mitigation

- Batch writes to reduce I/O operations
- Optimal file size: 50MB per Parquet file
- Columnar format for better compression
- Memory buffering before writing

### 4. Memory Management

```csharp
// Pre-allocate collections
var batch = new List<BufferedEvent>(optimalBatchSize);

// Use ValueTask for hot paths
public async ValueTask<IReadOnlyList<BufferedEvent>> TakeBatchAsync()

// Clear references after processing
batch.Clear();
```

### 5. Parallelization

```csharp
// Parallel partition processing
var tasks = partitions.Select(partition =>
    WritePartitionAsync(partition.Key, partition.Value));
    
await Task.WhenAll(tasks);
```

## Monitoring & Observability

### Key Metrics

**Buffer Health**
- `analytics_buffer_utilization_percent` - Current buffer usage
- `analytics_buffer_dropped_total` - Events dropped due to full buffer
- `analytics_batch_size` - Size of processed batches

**Processing Performance**
- `analytics_batch_processing_time_ms` - Time to process batch
- `analytics_export_duration_seconds` - Full export duration
- `analytics_events_per_second` - Processing throughput

**Error Tracking**
- `analytics_circuit_breaker_open` - Circuit breaker status
- `analytics_retry_count` - Number of retries
- `analytics_dlq_messages` - Dead letter queue depth

### Distributed Tracing

All operations include OpenTelemetry spans:
```csharp
using var activity = Activity.StartActivity("ProcessBufferedEvents");
activity?.SetTag("batch_size", events.Count);
activity?.SetTag("partition_count", partitions.Count);
```

### Health Checks

```csharp
public class AnalyticsHealthCheck : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(context)
    {
        var checks = new[]
        {
            CheckBufferHealth(),
            CheckStorageConnectivity(),
            CheckExportSchedule()
        };
        
        return checks.All(c => c.Healthy) 
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy();
    }
}
```

## Summary

The Wolverine-native architecture provides:

1. **Better Performance** - No thread pool starvation, efficient buffering
2. **Higher Reliability** - Durable messaging, automatic retries
3. **Improved Observability** - Metrics, tracing, health checks
4. **Easier Scaling** - Event-driven auto-scaling with KEDA
5. **Simpler Operations** - Kubernetes-native deployment options

By eliminating Task.Run and embracing Wolverine's native patterns, we've created a production-ready analytics pipeline that can handle millions of events per day with minimal operational overhead.