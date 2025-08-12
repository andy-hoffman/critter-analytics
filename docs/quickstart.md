# Quick Start Guide

Get Critter Analytics running in your application in just 5 minutes!

## Prerequisites

Before you begin, ensure you have:

- ✅ .NET 9.0 SDK or later
- ✅ PostgreSQL database (for Marten)
- ✅ A Wolverine/Marten application (or create a new one)
- ✅ Storage destination (S3, Azure Blob, or local filesystem for development)

## Installation

Add the Critter Analytics package to your project:

=== ".NET CLI"

    ```bash
    dotnet add package Critter.Analytics
    ```

=== "Package Manager"

    ```powershell
    Install-Package Critter.Analytics
    ```

=== "PackageReference"

    ```xml
    <PackageReference Include="Critter.Analytics" Version="1.0.0" />
    ```

## Basic Setup

### 1️⃣ Configure Marten with Analytics

```csharp title="Program.cs" hl_lines="6"
builder.Services.AddMarten(opts =>
{
    opts.Connection(connectionString);
    
    // Add analytics projections and documents
    opts.UseWolverineAnalytics();
});
```

### 2️⃣ Configure Wolverine with Analytics

```csharp title="Program.cs" hl_lines="6"
builder.Services.AddWolverine(opts =>
{
    opts.UseMarten(connectionString);
    
    // Add analytics side effects and handlers
    opts.UseWolverineAnalytics();
});
```

### 3️⃣ Add Analytics Services

```csharp title="Program.cs" hl_lines="2-7"
// Configure analytics with fluent API
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableRealTimeExport()
        .WithStorage(s => s.UseLocalFiles("/tmp/analytics")) // For development
        .IncludeAggregateTypes<Order, Customer>();
});
```

!!! success "That's it! Analytics is now enabled! 🎉"
    Events will be automatically captured and exported to your configured storage.

## Production Configuration

For production environments, use cloud storage and configure performance settings:

```csharp title="Production Setup"
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        // Enable real-time export with optimized settings
        .EnableRealTimeExport()
        .WithRealTimeOptions(rt =>
        {
            rt.BufferSize = 50_000;        // Large buffer for high volume
            rt.BatchSize = 5_000;          // Process in 5K batches
            rt.FlushInterval = TimeSpan.FromSeconds(30);
            rt.MaxConcurrentWrites = 3;    // Parallel writes
        })
        
        // Configure S3 storage
        .WithStorage(storage =>
        {
            storage.UseS3(s3 =>
            {
                s3.Bucket = "analytics-data-lake";
                s3.Prefix = "events/";
                s3.Region = "us-east-1";
                // Uses IAM role or environment credentials
            });
        })
        
        // Include your domain types
        .IncludeAggregateTypes<Order, Customer, Product>()
        
        // Add export schedules
        .AddSchedule("hourly", schedule =>
        {
            schedule.AsIncremental()
                    .Every(TimeSpan.FromHours(1))
                    .WithLookback(TimeSpan.FromHours(2));
        });
});
```

## Verify It's Working

### Check Health Endpoint

```bash
curl http://localhost:5000/health/ready
```

Expected response:
```json
{
  "status": "Healthy",
  "results": {
    "analytics": {
      "status": "Healthy",
      "data": {
        "buffer.count": 42,
        "buffer.capacity": 10000,
        "storage.healthy": true
      }
    }
  }
}
```

### Check Metrics

```bash
curl http://localhost:5000/metrics | grep analytics
```

You should see metrics like:
```
analytics_events_processed_total 1234
analytics_buffer_utilization_percent 4.2
analytics_export_duration_seconds 1.5
```

### Check Export Files

For local storage:
```bash
ls -la /tmp/analytics/exports/
```

For S3:
```bash
aws s3 ls s3://analytics-data-lake/events/ --recursive
```

## Your First Export

### Trigger a Manual Export

If you want to trigger an export immediately:

```csharp
// In a controller or background service
public class ExportController : ControllerBase
{
    private readonly IMessageBus _bus;
    
    [HttpPost("export/trigger")]
    public async Task<IActionResult> TriggerExport()
    {
        await _bus.PublishAsync(new ProcessBufferedEvents
        {
            TriggerReason = "manual",
            RequestedAt = DateTime.UtcNow
        });
        
        return Accepted("Export triggered");
    }
}
```

### View Exported Data

The exported Parquet files can be queried with various tools:

=== "Python + Pandas"

    ```python
    import pandas as pd
    
    # Read Parquet file
    df = pd.read_parquet('/tmp/analytics/exports/2024/01/15/events.parquet')
    
    # Analyze events
    print(df.head())
    print(f"Total events: {len(df)}")
    print(f"Event types: {df['event_type'].value_counts()}")
    ```

=== "DuckDB"

    ```sql
    -- Query Parquet directly with DuckDB
    SELECT 
        event_type,
        COUNT(*) as count,
        MIN(timestamp) as first_event,
        MAX(timestamp) as last_event
    FROM '/tmp/analytics/exports/**/*.parquet'
    GROUP BY event_type
    ORDER BY count DESC;
    ```

=== "AWS Athena"

    ```sql
    -- Create external table in Athena
    CREATE EXTERNAL TABLE analytics_events (
        event_id string,
        event_type string,
        stream_id string,
        timestamp timestamp,
        data string
    )
    STORED AS PARQUET
    LOCATION 's3://analytics-data-lake/events/';
    
    -- Query the data
    SELECT COUNT(*) FROM analytics_events
    WHERE date(timestamp) = current_date;
    ```

## Next Steps

Now that you have analytics running:

!!! tip "Recommended Next Steps"
    1. **📊 [Configure Storage](configuration/storage.md)** - Set up cloud storage for production
    2. **⏰ [Set Up Scheduling](configuration/scheduling.md)** - Configure automatic exports
    3. **🚀 [Deploy to Kubernetes](deployment/kubernetes.md)** - Scale with Kubernetes CronJobs
    4. **📈 [Add Monitoring](operations/monitoring.md)** - Set up metrics and alerting
    5. **🔍 [Learn the Architecture](architecture.md)** - Understand the Wolverine-native design

## Common Issues

??? question "Events not being captured?"
    
    Make sure you've added both Marten and Wolverine integration:
    ```csharp
    opts.UseWolverineAnalytics(); // Required on BOTH Marten and Wolverine
    ```

??? question "Buffer filling up?"
    
    Increase buffer size or reduce flush interval:
    ```csharp
    rt.BufferSize = 100_000;
    rt.FlushInterval = TimeSpan.FromSeconds(15);
    ```

??? question "Exports taking too long?"
    
    Enable parallelization:
    ```csharp
    perf.MaxParallelExports = 5;
    perf.QueryBatchSize = 50_000;
    ```

## Example Application

Here's a complete minimal example:

```csharp title="Complete Example"
using Marten;
using Wolverine;
using Critter.Analytics;

var builder = WebApplication.CreateBuilder(args);

// Configure Marten
builder.Services.AddMarten(opts =>
{
    opts.Connection("Host=localhost;Database=analytics_demo;Username=postgres;Password=postgres");
    opts.UseWolverineAnalytics();
})
.UseLightweightSessions()
.AddAsyncDaemon(DaemonMode.Solo);

// Configure Wolverine
builder.Services.AddWolverine(opts =>
{
    opts.UseMarten("Host=localhost;Database=analytics_demo;Username=postgres;Password=postgres");
    opts.UseWolverineAnalytics();
    opts.Policies.AutoApplyTransactions();
});

// Configure Analytics
builder.Services.AddWolverineAnalytics(analytics =>
{
    analytics
        .EnableRealTimeExport()
        .WithStorage(s => s.UseLocalFiles("./exports"))
        .IncludeAggregateTypes<SampleAggregate>();
});

// Add health checks
builder.Services.AddHealthChecks()
    .AddTypeActivatedCheck<AnalyticsHealthCheck>("analytics");

var app = builder.Build();

// Map health endpoints
app.MapHealthChecks("/health/ready");
app.MapHealthChecks("/health/live");

// Simple endpoint to create events
app.MapPost("/events", async (IDocumentSession session) =>
{
    var evt = new SampleEvent { Id = Guid.NewGuid(), Message = "Hello Analytics!" };
    session.Events.Append(Guid.NewGuid(), evt);
    await session.SaveChangesAsync();
    return Results.Ok(evt);
});

app.Run();

// Sample domain objects
public class SampleAggregate
{
    public Guid Id { get; set; }
    public string State { get; set; } = "";
    public DateTime LastModified { get; set; }
}

public record SampleEvent(Guid Id, string Message);
```

## Need Help?

- 📖 Check the [Architecture Guide](architecture.md) to understand how it works
- 🔧 See [Configuration Options](configuration.md) for advanced settings
- 🐛 Read [Troubleshooting](troubleshooting.md) for common issues
- 💬 Ask questions in [Slack](https://yourorg.slack.com/channels/analytics-support)