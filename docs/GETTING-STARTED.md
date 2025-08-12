# Getting Started with Critter Analytics

This guide will walk you through integrating Critter Analytics into your existing Wolverine/Marten application.

## Prerequisites

- .NET 9.0 or later
- An existing Wolverine/Marten application
- PostgreSQL database (for Marten)
- Cloud storage account (AWS S3, Azure Blob, or GCS) or local filesystem for development

## Installation

### Step 1: Install NuGet Packages

```bash
# Core library (required)
dotnet add package Critter.Analytics.Core

# Wolverine integration (required)
dotnet add package Critter.Analytics.Wolverine

# Marten integration (required)
dotnet add package Critter.Analytics.Marten

# Storage providers (choose one)
dotnet add package AWSSDK.S3              # For AWS S3
dotnet add package Azure.Storage.Blobs    # For Azure Blob Storage
dotnet add package Google.Cloud.Storage.V1 # For Google Cloud Storage
```

## Basic Integration

### Step 2: Configure Marten

Add analytics projections to your existing Marten configuration:

```csharp
using Critter.Analytics.Marten.Extensions;

builder.Services.AddMarten(opts =>
{
    // Your existing Marten configuration
    opts.Connection(connectionString);
    opts.UseSystemTextJsonForSerialization();
    
    // Add Critter Analytics projections
    opts.UseAnalytics(analytics =>
    {
        // Optional: Configure which events to track
        analytics.TrackEventTypes<OrderPlaced, OrderShipped, OrderCancelled>();
        
        // Optional: Configure export triggers
        analytics.TriggerExportWhenEventCountReaches(10_000);
    });
});
```

### Step 3: Configure Wolverine

Add analytics handlers and side effects to your Wolverine configuration:

```csharp
using Critter.Analytics.Wolverine.Configuration;

builder.Services.AddWolverine(opts =>
{
    // Your existing Wolverine configuration
    opts.UseMarten();
    
    // Add Critter Analytics
    opts.UseAnalytics(analytics =>
    {
        // Side effects capture events without blocking
        analytics.EnableSideEffects();
        
        // Message handlers process exports durably
        analytics.EnableHandlers();
        
        // Optional: Configure retry policies
        analytics.WithRetryPolicy(retry =>
        {
            retry.MaxAttempts = 3;
            retry.BackoffMultiplier = 2;
        });
    });
});
```

### Step 4: Configure Analytics Services

```csharp
using Critter.Analytics.Configuration;

builder.Services.AddCritterAnalytics(config =>
{
    // Configure storage (required)
    config.UseS3Storage(s3 =>
    {
        s3.BucketName = "my-analytics-bucket";
        s3.Prefix = "exports/";
        // AWS credentials from IAM role or environment
    });
    
    // Enable real-time export (optional)
    config.EnableRealTimeExport(realtime =>
    {
        realtime.BufferSize = 10_000;
        realtime.FlushInterval = TimeSpan.FromMinutes(1);
    });
    
    // Configure what to export
    config.ExportAggregates<Order, Customer, Product>();
});
```

### Step 5: Add Health Checks (Optional but Recommended)

```csharp
builder.Services.AddHealthChecks()
    .AddCritterAnalytics()
    .AddNpgSql(connectionString);

// In your app configuration
app.MapHealthChecks("/health");
```

## Configuration Examples

### Development Configuration

For local development with file storage:

```csharp
builder.Services.AddCritterAnalytics(config =>
{
    // Use local storage for development
    config.UseLocalStorage("/tmp/analytics/exports");
    
    // Smaller buffers for testing
    config.EnableRealTimeExport(rt =>
    {
        rt.BufferSize = 100;
        rt.FlushInterval = TimeSpan.FromSeconds(10);
        rt.BatchSize = 10;
    });
    
    // Export everything for testing
    config.ExportAll();
    
    // Enable debug logging
    config.EnableDebugLogging();
});
```

### Production Configuration

For production with AWS S3:

```csharp
builder.Services.AddCritterAnalytics(config =>
{
    // AWS S3 with production settings
    config.UseS3Storage(s3 =>
    {
        s3.BucketName = Configuration["Analytics:S3:Bucket"];
        s3.Prefix = $"exports/{Environment.EnvironmentName}/";
        s3.Region = RegionEndpoint.USEast1;
        s3.UseServerSideEncryption = true;
    });
    
    // Production buffer settings
    config.EnableRealTimeExport(rt =>
    {
        rt.BufferSize = 100_000;
        rt.FlushInterval = TimeSpan.FromMinutes(5);
        rt.BatchSize = 5_000;
        rt.MaxConcurrentWrites = 5;
        rt.BufferFullStrategy = BufferFullStrategy.DropOldest;
    });
    
    // Scheduled exports
    config.AddSchedule("hourly-incremental", schedule =>
    {
        schedule.Incremental()
                .Every(TimeSpan.FromHours(1))
                .WithLookback(TimeSpan.FromMinutes(10));
    });
    
    config.AddSchedule("daily-full", schedule =>
    {
        schedule.Full()
                .DailyAt(TimeOnly.Parse("02:00"))
                .WithTimeout(TimeSpan.FromHours(4));
    });
    
    // Performance tuning
    config.Performance(perf =>
    {
        perf.ParquetOptions.CompressionLevel = CompressionLevel.Snappy;
        perf.ParquetOptions.RowGroupSize = 100_000;
        perf.MaxMemoryUsageMB = 512;
    });
    
    // Monitoring
    config.EnableMetrics();
    config.EnableTracing();
});
```

## Testing Your Integration

### 1. Verify Event Capture

```csharp
// In a test or controller
public class TestController : ControllerBase
{
    private readonly IDocumentSession _session;
    
    [HttpPost("test-event")]
    public async Task<IActionResult> CreateTestEvent()
    {
        var order = new Order { Id = Guid.NewGuid(), Total = 100 };
        _session.Events.Append(order.Id, new OrderPlaced(order));
        await _session.SaveChangesAsync();
        
        // Event will be automatically captured by Critter Analytics
        return Ok("Event created");
    }
}
```

### 2. Trigger Manual Export

```csharp
// Inject the export coordinator
public class ExportController : ControllerBase
{
    private readonly IMessageBus _bus;
    
    [HttpPost("export/trigger")]
    public async Task<IActionResult> TriggerExport()
    {
        // Send export command via Wolverine
        await _bus.SendAsync(new RunIncrementalExport 
        { 
            ScheduleName = "manual",
            Since = DateTime.UtcNow.AddHours(-1)
        });
        
        return Accepted("Export triggered");
    }
}
```

### 3. Check Export Status

```csharp
// Check metrics endpoint
GET /metrics

# Look for:
# critter_export_records_total
# critter_buffer_utilization_percent
# critter_export_duration_seconds
```

## Common Configuration Scenarios

### Filtering Events

```csharp
config
    // Only export specific event types
    .ExportEvents<OrderPlaced, OrderShipped>()
    
    // Filter out internal events
    .WithEventFilter(e => !e.Type.StartsWith("Internal"))
    
    // Only export events from specific streams
    .WithStreamFilter(s => s.Type == "Order" || s.Type == "Customer");
```

### Custom Partitioning

```csharp
config.WithPartitioning(partition =>
{
    // Partition by date and event type
    partition.ByDate(DatePartition.Daily)
             .ByField("Type")
             .ByField("TenantId"); // Multi-tenant support
});
```

### Multiple Storage Targets

```csharp
// Primary storage
config.UseS3Storage("production-bucket", "events/");

// Archive storage for full exports
config.AddArchiveStorage(archive =>
{
    archive.UseS3("archive-bucket", "archive/");
    archive.OnlyForFullExports();
    archive.WithCompression(CompressionLevel.Maximum);
});
```

### Circuit Breaker Configuration

```csharp
config.WithCircuitBreaker(cb =>
{
    cb.FailureThreshold = 5;
    cb.SamplingDuration = TimeSpan.FromMinutes(1);
    cb.MinimumThroughput = 10;
    cb.BreakDuration = TimeSpan.FromMinutes(5);
});
```

## Monitoring and Observability

### Metrics

Critter Analytics automatically exposes Prometheus metrics:

```yaml
# Prometheus scrape config
scrape_configs:
  - job_name: 'critter-analytics'
    static_configs:
      - targets: ['your-app:80']
    metrics_path: '/metrics'
```

Key metrics to monitor:
- `critter_buffer_utilization_percent` - Buffer capacity usage
- `critter_export_duration_seconds` - Export operation duration
- `critter_export_records_total` - Total records exported
- `critter_export_errors_total` - Export failures

### Logging

Configure structured logging:

```csharp
builder.Services.AddLogging(logging =>
{
    logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.TimestampFormat = "yyyy-MM-dd HH:mm:ss";
    });
});

// Set log level for Critter Analytics
{
  "Logging": {
    "LogLevel": {
      "Critter.Analytics": "Information"
    }
  }
}
```

### OpenTelemetry Tracing

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing =>
    {
        tracing.AddSource("Critter.Analytics.*")
               .AddSource("Wolverine")
               .AddSource("Marten");
        
        tracing.AddOtlpExporter(options =>
        {
            options.Endpoint = new Uri("http://otel-collector:4317");
        });
    });
```

## Troubleshooting

### Events Not Being Exported

1. Check buffer metrics - is the buffer filling up?
2. Verify storage permissions
3. Check Wolverine message processing
4. Review logs for errors

### High Memory Usage

1. Reduce buffer size
2. Decrease batch size
3. Enable compression
4. Use DropOldest strategy for buffer

### Slow Exports

1. Increase concurrent writes
2. Optimize Parquet row group size
3. Enable compression
4. Check network bandwidth to storage

## Next Steps

- Read the [Architecture Guide](ARCHITECTURE.md) to understand the internals
- Review [Configuration Options](configuration.md) for advanced settings
- Check out the [Sample Application](../samples/README.md) for a complete example
- Join our [Discord community](https://discord.gg/critter) for support

## Getting Help

- 📚 [Documentation](https://github.com/yourusername/critter-analytics/docs)
- 🐛 [Issue Tracker](https://github.com/yourusername/critter-analytics/issues)
- 💬 [Discussions](https://github.com/yourusername/critter-analytics/discussions)
- 📧 Email: support@critter-analytics.dev