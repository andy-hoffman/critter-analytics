# Configuration Guide

## Table of Contents
- [Quick Configuration](#quick-configuration)
- [Service Registration](#service-registration)
- [Real-time Export Configuration](#real-time-export-configuration)
- [Storage Configuration](#storage-configuration)
- [Scheduling Configuration](#scheduling-configuration)
- [Type Configuration](#type-configuration)
- [Performance Tuning](#performance-tuning)
- [Environment Variables](#environment-variables)
- [Configuration Examples](#configuration-examples)

## Quick Configuration

### Minimal Setup

```csharp
// Bare minimum configuration
builder.Services.AddWolverineAnalytics();
```

This gives you:
- ✅ Real-time export enabled
- ✅ Local file storage in `/tmp/analytics`
- ✅ 10,000 event buffer
- ✅ 1-minute flush interval

### Recommended Production Setup

```csharp
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableRealTimeExport()
        .WithStorage(s => s.UseS3("my-bucket"))
        .IncludeAggregateTypes<Order, Customer>();
});
```

## Service Registration

### AddWolverineAnalytics

The main registration method with fluent configuration:

```csharp
builder.Services.AddWolverineAnalytics(analytics =>
{
    // Configuration here
});
```

### Marten Integration

```csharp
builder.Services.AddMarten(opts =>
{
    opts.Connection(connectionString);
    opts.UseWolverineAnalytics(); // Adds projections and documents
});
```

What this adds:
- `AnalyticsExportCheckpoint` document schema
- `AnalyticsExportTriggerProjection` (inline)
- `AnalyticsExportCoordinatorProjection` (async)
- Event metadata configuration

### Wolverine Integration

```csharp
builder.Services.AddWolverine(opts =>
{
    opts.UseMarten(connectionString);
    opts.UseWolverineAnalytics(); // Adds handlers and routing
});
```

What this adds:
- Message handlers for analytics processing
- Durable local queues
- Retry policies
- Error handling

## Real-time Export Configuration

### RealTimeExportOptions

```csharp
analytics.WithRealTimeOptions(rt =>
{
    // Buffer configuration
    rt.BufferSize = 50_000;           // Max events in buffer
    rt.BatchSize = 5_000;             // Events per batch
    rt.FlushInterval = TimeSpan.FromSeconds(30); // Max time between flushes
    
    // Performance settings
    rt.MaxConcurrentWrites = 3;       // Parallel write operations
    rt.OptimalFileSize = 50 * 1024 * 1024; // 50MB target file size
    
    // Backpressure settings
    rt.EnableBackpressure = true;     // Drop events if buffer full
    rt.BackpressureThreshold = 0.9;   // Warn at 90% capacity
});
```

### Buffer Strategy

```csharp
// Choose buffer behavior when full
analytics.WithBufferStrategy(BufferFullStrategy.DropOldest); // Default

// Options:
// - DropOldest: Remove oldest events (recommended)
// - DropWrite: Drop new events
// - Wait: Block until space available (not recommended)
```

## Storage Configuration

### S3 Storage (AWS)

```csharp
analytics.WithStorage(storage =>
{
    storage.UseS3(s3 =>
    {
        s3.Bucket = "analytics-data-lake";
        s3.Prefix = "events/";              // Optional prefix
        s3.Region = "us-east-1";            // AWS region
        
        // Authentication options:
        // Option 1: IAM Role (recommended for EKS)
        s3.UseIAMRole = true;
        
        // Option 2: Explicit credentials
        s3.AccessKeyId = "AKIA...";
        s3.SecretAccessKey = "secret";
        
        // Option 3: Environment variables (automatic)
        // AWS_ACCESS_KEY_ID
        // AWS_SECRET_ACCESS_KEY
        
        // Advanced options
        s3.ServerSideEncryption = ServerSideEncryption.AES256;
        s3.StorageClass = StorageClass.IntelligentTiering;
        s3.UseTransferAcceleration = true;
    });
});
```

### Azure Blob Storage

```csharp
analytics.WithStorage(storage =>
{
    storage.UseAzureBlob(azure =>
    {
        azure.ConnectionString = "DefaultEndpointsProtocol=https;...";
        azure.ContainerName = "analytics";
        azure.Prefix = "events/";
        
        // Advanced options
        azure.AccessTier = AccessTier.Cool;
        azure.UseHierarchicalNamespace = true; // For Data Lake Gen2
    });
});
```

### Google Cloud Storage

```csharp
analytics.WithStorage(storage =>
{
    storage.UseGoogleCloud(gcs =>
    {
        gcs.Bucket = "analytics-bucket";
        gcs.ProjectId = "my-project";
        gcs.Prefix = "events/";
        
        // Authentication
        gcs.CredentialsPath = "/path/to/service-account.json";
        // Or use Application Default Credentials
        
        // Advanced options
        gcs.StorageClass = "NEARLINE";
        gcs.Location = "us-central1";
    });
});
```

### Local File Storage (Development)

```csharp
analytics.WithStorage(storage =>
{
    storage.UseLocalFiles(local =>
    {
        local.BasePath = "/var/analytics/exports";
        local.CreateDirectoryIfNotExists = true;
        local.MaxFileSizeMB = 100;
    });
});
```

## Scheduling Configuration

### Internal Wolverine Scheduling

```csharp
analytics
    // Hourly incremental exports
    .AddSchedule("hourly", schedule =>
    {
        schedule.AsIncremental()
                .Every(TimeSpan.FromHours(1))
                .WithLookback(TimeSpan.FromHours(2)) // Include 2hr overlap
                .IncludeEventStreams()
                .IncludeAggregates();
    })
    
    // Daily full export at 2 AM
    .AddSchedule("daily", schedule =>
    {
        schedule.AsFull()
                .DailyAt(new TimeOnly(2, 0))
                .IncludeAll();
    })
    
    // Weekly archive on Sunday at 3 AM
    .AddSchedule("weekly-archive", schedule =>
    {
        schedule.AsFull()
                .WeeklyOn(DayOfWeek.Sunday)
                .At(new TimeOnly(3, 0))
                .WithCompression(CompressionLevel.Maximum);
    })
    
    // Monthly aggregation on first day
    .AddSchedule("monthly", schedule =>
    {
        schedule.AsAggregation()
                .MonthlyOnDay(1)
                .At(new TimeOnly(0, 30))
                .IncludeTimeSeries();
    });
```

### External Kubernetes Scheduling

For Kubernetes CronJobs, disable internal scheduling:

```csharp
analytics.DisableInternalScheduling();
```

Then use the CLI in your CronJob:

```yaml
spec:
  schedule: "0 2 * * *"
  jobTemplate:
    spec:
      template:
        spec:
          containers:
          - name: exporter
            args: ["full", "--schedule", "daily"]
```

## Type Configuration

### Aggregate Types

```csharp
// Explicitly specify aggregate types to export
analytics.IncludeAggregateTypes<Order, Customer, Product>();

// Or use assembly scanning
analytics.IncludeAggregatesFromAssembly(typeof(Order).Assembly);

// With filter
analytics.IncludeAggregatesFromAssembly(
    typeof(Order).Assembly,
    type => type.Namespace?.StartsWith("MyApp.Domain") ?? false);
```

### Event Types

```csharp
// Include specific event types
analytics.IncludeEventTypes<OrderPlaced, OrderShipped, OrderCancelled>();

// Exclude certain events
analytics.ExcludeEventTypes<SystemEvent, InternalEvent>();

// Use pattern matching
analytics.IncludeEventsByPattern("*Order*");
analytics.ExcludeEventsByPattern("*Internal*");
```

### Time Series Projections

```csharp
// Add custom time series projections
analytics.IncludeTimeSeriesProjections<DailyOrderMetrics, HourlyRevenueMetrics>();

// Or register projection types
analytics.AddTimeSeriesProjection<CustomMetricsProjection>();
```

## Performance Tuning

### Query Performance

```csharp
analytics.WithPerformance(perf =>
{
    // Query settings
    perf.QueryBatchSize = 25_000;        // Records per query
    perf.MaxParallelQueries = 3;         // Concurrent DB queries
    perf.QueryTimeout = TimeSpan.FromMinutes(5);
    
    // Export parallelism
    perf.MaxParallelExports = 5;         // Concurrent export operations
    perf.MaxParallelPartitions = 10;     // Concurrent partition writes
    
    // Memory settings
    perf.MaxMemoryBufferMB = 500;        // Max memory for buffering
    perf.EnableMemoryPressureMonitoring = true;
});
```

### Circuit Breaker

```csharp
analytics.WithCircuitBreaker(cb =>
{
    cb.Enabled = true;
    cb.FailureThreshold = 5;             // Failures before opening
    cb.SuccessThreshold = 2;             // Successes to close
    cb.Timeout = TimeSpan.FromMinutes(5); // Time before retry
    cb.SamplingDuration = TimeSpan.FromSeconds(30);
});
```

### Retry Policies

```csharp
analytics.WithRetryPolicy(retry =>
{
    retry.MaxAttempts = 3;
    retry.InitialDelay = TimeSpan.FromMilliseconds(100);
    retry.MaxDelay = TimeSpan.FromSeconds(30);
    retry.BackoffMultiplier = 2.0;       // Exponential backoff
    retry.AddJitter = true;               // Randomize delays
});
```

## Environment Variables

### Core Settings

```bash
# Database connection
ConnectionStrings__DefaultConnection=Host=localhost;Database=marten;

# Analytics enabled
Analytics__Enabled=true
Analytics__EnableRealTimeExport=true

# Buffer settings
Analytics__RealTimeExport__BufferSize=50000
Analytics__RealTimeExport__BatchSize=5000
Analytics__RealTimeExport__FlushInterval=00:00:30
```

### Storage Settings

```bash
# Storage provider
Analytics__Storage__Provider=S3

# S3 configuration
Analytics__Storage__S3__Bucket=analytics-bucket
Analytics__Storage__S3__Region=us-east-1
Analytics__Storage__S3__Prefix=exports/

# AWS credentials (if not using IAM role)
AWS_ACCESS_KEY_ID=AKIA...
AWS_SECRET_ACCESS_KEY=secret...
```

### Performance Settings

```bash
# Performance tuning
Analytics__Performance__MaxParallelExports=5
Analytics__Performance__QueryBatchSize=25000
Analytics__Performance__EnableCircuitBreaker=true

# Circuit breaker
Analytics__CircuitBreaker__FailureThreshold=5
Analytics__CircuitBreaker__Timeout=00:05:00
```

### Monitoring Settings

```bash
# OpenTelemetry
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317
OTEL_SERVICE_NAME=analytics-exporter
OTEL_RESOURCE_ATTRIBUTES=service.version=1.0.0

# Metrics
Analytics__Metrics__Enabled=true
Analytics__Metrics__ExportInterval=00:00:30
```

## Configuration Examples

### High-Volume Production

```csharp
// For >1M events/day
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableRealTimeExport()
        .WithRealTimeOptions(rt =>
        {
            rt.BufferSize = 100_000;
            rt.BatchSize = 10_000;
            rt.FlushInterval = TimeSpan.FromSeconds(15);
            rt.MaxConcurrentWrites = 5;
        })
        .WithStorage(s => s.UseS3("analytics-prod"))
        .WithPerformance(perf =>
        {
            perf.MaxParallelExports = 10;
            perf.QueryBatchSize = 50_000;
        })
        .AddSchedule("frequent", s => s
            .AsIncremental()
            .Every(TimeSpan.FromMinutes(15)));
});
```

### Low-Volume Development

```csharp
// For <10K events/day
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableRealTimeExport()
        .WithRealTimeOptions(rt =>
        {
            rt.BufferSize = 1_000;
            rt.BatchSize = 100;
            rt.FlushInterval = TimeSpan.FromMinutes(5);
        })
        .WithStorage(s => s.UseLocalFiles("/tmp/analytics"))
        .AddSchedule("daily", s => s
            .AsFull()
            .DailyAt(new TimeOnly(3, 0)));
});
```

### Compliance-Focused

```csharp
// With encryption and audit logging
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableAuditLogging()
        .EnableEncryption()
        .WithStorage(s => s.UseS3(s3 =>
        {
            s3.Bucket = "analytics-secure";
            s3.ServerSideEncryption = ServerSideEncryption.KMS;
            s3.KMSKeyId = "arn:aws:kms:...";
        }))
        .WithDataRetention(retention =>
        {
            retention.EventRetentionDays = 2555; // 7 years
            retention.AggregateRetentionDays = 365;
            retention.EnableAutoPurge = true;
        });
});
```

### Multi-Tenant

```csharp
// Partition by tenant
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableMultiTenancy()
        .WithPartitioning(p =>
        {
            p.PartitionBy = PartitionStrategy.Tenant;
            p.TenantIdExtractor = (evt) => evt.GetTenantId();
        })
        .WithStorage(s => s.UseS3(s3 =>
        {
            s3.Bucket = "analytics-multitenant";
            s3.Prefix = "{tenant}/"; // Placeholder replaced at runtime
        }));
});
```

## Configuration Validation

The library validates configuration at startup:

```csharp
// Add configuration validation
builder.Services.AddOptions<AnalyticsOptions>()
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Custom validation
builder.Services.AddSingleton<IValidateOptions<AnalyticsOptions>, AnalyticsOptionsValidator>();

public class AnalyticsOptionsValidator : IValidateOptions<AnalyticsOptions>
{
    public ValidateOptionsResult Validate(string name, AnalyticsOptions options)
    {
        if (options.RealTimeExport.BufferSize < options.RealTimeExport.BatchSize)
        {
            return ValidateOptionsResult.Fail("Buffer size must be >= batch size");
        }
        
        return ValidateOptionsResult.Success;
    }
}
```

## Configuration Hot Reload

Support for configuration changes without restart:

```csharp
// Enable hot reload
builder.Services.Configure<AnalyticsOptions>(
    builder.Configuration.GetSection("Analytics"));

// Monitor for changes
builder.Services.AddSingleton<IOptionsMonitor<AnalyticsOptions>>();

// React to changes
public class ConfigurationChangeHandler
{
    public ConfigurationChangeHandler(IOptionsMonitor<AnalyticsOptions> options)
    {
        options.OnChange(newOptions =>
        {
            // Handle configuration changes
            UpdateBufferSize(newOptions.RealTimeExport.BufferSize);
        });
    }
}
```

## Next Steps

- See [Deployment Guide](deployment.md) for Kubernetes configuration
- See [Performance Tuning](performance.md) for optimization tips
- See [Troubleshooting](troubleshooting.md) for common issues