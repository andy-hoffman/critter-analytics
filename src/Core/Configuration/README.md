# Critter.Analytics Configuration System

This comprehensive configuration system provides production-ready configuration management for the Critter.Analytics library with validation, environment profiles, dynamic updates, health checks, and migration support.

## Features

- **Comprehensive Validation**: FluentValidation-based validation with detailed error messages and warnings
- **Environment Profiles**: Pre-built profiles for Development, Staging, Production, and Testing environments
- **Dynamic Updates**: Runtime configuration change detection and handling
- **Health Checks**: Built-in health checks for configuration, storage connectivity, and performance profiling
- **Migration Support**: Automatic configuration migration between library versions
- **Security Validation**: Built-in security checks and recommendations

## Quick Start

### Basic Setup

```csharp
// Program.cs
var builder = WebApplication.CreateBuilder(args);

// Add comprehensive analytics configuration
builder.Services.AddAnalyticsConfiguration(builder.Configuration, setup =>
{
    setup.EnableDynamicUpdates = true;
    setup.EnableHealthChecks = true;
    setup.EnablePerformanceHealthCheck = true;
});

// Configure analytics with environment profiles
builder.Services.ConfigureAnalyticsWithProfiles(
    builder.Configuration, 
    EnvironmentType.Production); // Auto-detected if not specified

var app = builder.Build();

// Add health check endpoint
app.MapHealthChecks("/health");

app.Run();
```

### Configuration with Environment Profiles

```csharp
// Automatic environment detection and configuration
builder.Services.AddAnalyticsConfiguration(builder.Configuration, setup =>
{
    setup.EnableDynamicUpdates = true;
    setup.EnableHealthChecks = true;
});

// Or explicit environment specification
builder.Services.ConfigureAnalyticsWithProfiles(
    builder.Configuration,
    EnvironmentType.Production);
```

### Manual Configuration with Validation

```csharp
var options = new AnalyticsOptionsBuilder()
    .WithStorage(storage => storage
        .UseS3(s3 => s3
            .WithBucket("my-analytics-bucket")
            .WithRegion("us-east-1")
            .WithPrefix("analytics/"))
        .ConfigureAdvanced(opts =>
        {
            opts.MaxRetryAttempts = 5;
            opts.EnableMultipartUpload = true;
            opts.PartSize = 10 * 1024 * 1024; // 10MB
        }))
    
    .AddSchedule("frequent-incremental", schedule => schedule
        .AsIncremental()
        .Every(TimeSpan.FromMinutes(5))
        .WithLookback(TimeSpan.FromMinutes(10))
        .IncludeEventStreams()
        .IncludeAggregates())
    
    .AddSchedule("daily-full", schedule => schedule
        .AsFull()
        .At(new TimeOnly(2, 0))
        .WithLookback(TimeSpan.FromMinutes(5))
        .IncludeAll())
    
    .EnableRealTimeExport(realTime =>
    {
        realTime.BufferSize = 50000;
        realTime.BatchSize = 2500;
        realTime.FlushInterval = TimeSpan.FromSeconds(30);
        realTime.OptimalFileSize = 100 * 1024 * 1024; // 100MB
        realTime.EnableDeduplication = true;
    })
    
    .WithPerformance(perf => perf
        .WithMaxParallelExports(Environment.ProcessorCount)
        .WithQueryBatchSize(25000)
        .EnableCircuitBreaker()
        .EnableBackpressure()
        .ConfigureAdvanced(opts =>
        {
            opts.QueryTimeout = TimeSpan.FromMinutes(10);
            opts.MaxMemoryUsageBytes = 4L * 1024 * 1024 * 1024; // 4GB
        }))
    
    .WithEventFilter(filter =>
    {
        filter.ExcludeEventTypes.AddRange(new[]
        {
            "*Password*",
            "*Secret*",
            "*Internal*"
        });
    })
    
    .WithAggregateExport(aggregate =>
    {
        aggregate.BatchSize = 10000;
        aggregate.EnableCompression = true;
        aggregate.EnableChangeTracking = true;
        aggregate.EnablePartitioning = true;
    })
    
    .Build(); // Automatically validates configuration
```

## Environment Profiles

### Development Profile
- Uses local storage for easy debugging
- Enables test mode for synchronous operations
- Conservative resource usage
- Fast feedback with small buffers and short timeouts
- Disabled circuit breaker and backpressure for simpler debugging

### Staging Profile
- Uses cloud storage (S3/Azure/GCP)
- Production-like settings with conservative limits
- Enables all resilience patterns (circuit breaker, backpressure)
- Moderate performance settings
- Real-time export with reasonable buffers

### Production Profile
- High-performance settings optimized for production workloads
- Full resilience with circuit breaker, backpressure, and retries
- Large buffers and optimal file sizes for query performance
- Multiple schedules (frequent incremental, daily/weekly full exports)
- Built-in security with event filtering
- Advanced features like compression, partitioning, and schema evolution

### Testing Profile
- Deterministic, single-threaded execution
- Minimal resource usage
- Fast timeouts for quick test execution
- Local storage for test isolation
- Simplified configuration without resilience patterns

## Configuration Validation

The system provides comprehensive validation with detailed error messages:

```csharp
// Validation happens automatically during Build()
try
{
    var options = builder.Build();
}
catch (ValidationException ex)
{
    // Handle validation errors
    foreach (var error in ex.Errors)
    {
        Console.WriteLine($"Validation Error: {error.ErrorMessage}");
    }
}
```

### Validation Rules Include:
- **Resource limits**: Memory usage, CPU utilization, and system resource validation
- **Security checks**: Event filtering validation and sensitive data protection
- **Performance optimization**: Buffer sizes, batch sizes, and throughput recommendations
- **Configuration consistency**: Cross-validation between related settings
- **Environment suitability**: Profile-specific validation rules

## Dynamic Configuration Updates

```csharp
// Register change handlers
builder.Services.AddTransient<IConfigurationChangeHandler, CustomChangeHandler>();

// Built-in handlers for logging and metrics are included automatically
```

### Configuration Change Detection
- **Storage changes**: Provider, connection settings, performance parameters
- **Schedule changes**: Added, removed, or modified schedules
- **Real-time export**: Buffer sizes, batch settings, flush intervals
- **Performance settings**: Parallelism, circuit breaker, backpressure
- **Feature enablement**: Export types, filtering, advanced features

### Change Impact Assessment
- **High Impact**: Requires restart (storage provider, buffer sizes)
- **Medium Impact**: Runtime adjustable (batch sizes, timeouts)
- **Low Impact**: Immediately effective (retry attempts, logging levels)

## Health Checks

### Built-in Health Checks
1. **Configuration Health Check**: Validates current configuration
2. **Storage Connectivity**: Tests storage provider connectivity with read/write operations
3. **Performance Profile**: Analyzes resource utilization and performance settings

```csharp
// Add to health checks
builder.Services.AddHealthChecks()
    .AddCheck<ConfigurationHealthCheck>("analytics-configuration")
    .AddCheck<StorageConnectivityHealthCheck>("analytics-storage")
    .AddCheck<PerformanceProfileHealthCheck>("analytics-performance");
```

### Health Check Data
- Configuration validation results
- Storage provider response times
- Resource utilization estimates
- Performance optimization recommendations
- Security validation status

## Configuration Migration

Automatic migration between library versions:

```csharp
// Migrations are applied automatically during startup
var migrationService = serviceProvider.GetService<ConfigurationMigrationService>();

// Check if migration is needed
if (migrationService.IsMigrationNeeded(currentConfig))
{
    var result = migrationService.MigrateToCurrentVersion(currentConfig);
    if (result.Success)
    {
        Console.WriteLine($"Migrated from {result.FromVersion} to {result.ToVersion}");
    }
}
```

### Supported Migrations
- **v1.0.0 → v1.1.0**: Adds real-time export and performance configuration
- **v1.1.0 → v1.2.0**: Adds event filtering and checkpoint compaction
- **Future versions**: Automatic detection and application

## Advanced Configuration

### Custom Configuration Profiles
```csharp
public class CustomProfile : ConfigurationProfile
{
    public override EnvironmentType Environment => EnvironmentType.Production;
    public override string Name => "High-Performance Custom";
    
    public override void Configure(AnalyticsOptionsBuilder builder)
    {
        // Custom configuration logic
        builder.WithPerformance(perf => perf
            .WithMaxParallelExports(Environment.ProcessorCount * 2)
            .WithQueryBatchSize(50000));
    }
    
    public override void ValidateForEnvironment(AnalyticsOptions options)
    {
        // Custom validation logic
        if (options.Performance.MaxParallelExports < Environment.ProcessorCount)
            throw new InvalidOperationException("Insufficient parallelism for high-performance profile");
    }
}

// Register custom profile
builder.Services.AddTransient<CustomProfile>();
```

### Custom Change Handlers
```csharp
public class CustomConfigurationChangeHandler : IConfigurationChangeHandler
{
    public async Task HandleChangeAsync(ConfigurationChangeEventArgs args, CancellationToken cancellationToken)
    {
        // Custom logic for handling configuration changes
        if (args.ChangeType == ConfigurationChangeType.Performance)
        {
            // Restart performance-sensitive components
            await RestartPerformanceComponents();
        }
    }
}
```

### Custom Validators
```csharp
public class CustomAnalyticsOptionsValidator : AbstractValidator<AnalyticsOptions>
{
    public CustomAnalyticsOptionsValidator()
    {
        // Add custom validation rules
        RuleFor(x => x.Performance.MaxParallelExports)
            .Must(BeOptimalForCurrentSystem)
            .WithMessage("Performance settings not optimal for current system");
    }
    
    private bool BeOptimalForCurrentSystem(int maxParallelExports)
    {
        // Custom validation logic
        return maxParallelExports <= Environment.ProcessorCount * 1.5;
    }
}
```

## Configuration Options Reference

### Core Configuration
- `EnableEventStreamExport`: Export raw event streams
- `EnableAggregateExport`: Export aggregate snapshots
- `EnableTimeSeriesExport`: Export time-series data
- `EnableRealTimeExport`: Enable real-time streaming export
- `TrackExportState`: Enable resumable exports with state tracking
- `TestMode`: Enable test mode for deterministic behavior

### Storage Configuration
- `Provider`: Storage provider (Local, S3, AzureBlob, GoogleCloud)
- `ConnectionString`: Provider-specific connection string
- `MaxRetryAttempts`: Retry attempts for failed operations
- `RetryDelay`: Delay between retry attempts
- `Timeout`: Operation timeout
- `MaxConcurrentUploads`: Maximum concurrent upload operations
- `EnableMultipartUpload`: Enable multipart uploads for large files
- `PartSize`: Size of each part in multipart uploads

### Performance Configuration
- `MaxParallelExports`: Maximum parallel export operations
- `QueryBatchSize`: Database query batch size
- `QueryTimeout`: Query operation timeout
- `ExportTimeout`: Overall export operation timeout
- `MaxMemoryUsageBytes`: Maximum memory usage limit
- `MaxDatabaseConnections`: Maximum database connections
- `EnableCircuitBreaker`: Enable circuit breaker pattern
- `EnableBackpressure`: Enable backpressure management

### Real-time Export Configuration
- `BufferSize`: In-memory event buffer size
- `BatchSize`: Export batch size
- `FlushInterval`: Automatic flush interval
- `MaxBatchAge`: Maximum age before forced flush
- `OptimalFileSize`: Target file size for optimal query performance
- `MaxConcurrentWrites`: Maximum concurrent write operations
- `EnableDeduplication`: Enable event deduplication
- `BackpressureThresholdPercent`: Backpressure activation threshold

### Schedule Configuration
- `Name`: Unique schedule name
- `Type`: Export type (Full or Incremental)
- `Interval`: Recurring interval
- `DailyAt`: Daily schedule time
- `WeeklyOn`: Weekly schedule day
- `MonthlyOnDay`: Monthly schedule day
- `LookbackWindow`: Lookback window for late events
- `InitialDelay`: Delay before first execution

## Best Practices

1. **Use Environment Profiles**: Start with built-in profiles and customize as needed
2. **Enable Validation**: Always validate configuration before deployment
3. **Monitor Health Checks**: Use health checks to detect configuration issues early
4. **Test Configuration Changes**: Use staging environments to validate changes
5. **Review Security Settings**: Ensure event filtering excludes sensitive data
6. **Optimize for Your Workload**: Adjust buffer sizes and batch sizes based on your data volume
7. **Plan for Growth**: Configure resource limits with room for expansion
8. **Enable Migration**: Keep migration service enabled for seamless updates

## Troubleshooting

### Common Validation Errors
- **"At least one export type must be enabled"**: Enable EventStream, Aggregate, or TimeSeries export
- **"Buffer size exceeds memory limits"**: Reduce buffer size or increase memory limits
- **"Schedule names must be unique"**: Ensure all schedule names are unique
- **"Storage provider configuration invalid"**: Check provider-specific settings (bucket names, regions)

### Performance Issues
- **High memory usage**: Reduce buffer sizes, batch sizes, or parallelism
- **Slow exports**: Increase batch sizes, reduce parallelism, or optimize queries
- **Storage timeouts**: Increase timeout values or reduce concurrent operations

### Security Warnings
- **"Filter configuration is overly permissive"**: Add event filtering to exclude sensitive data
- **"No event filtering configured"**: Consider adding filtering for production environments

For more information, see the official documentation and examples in the samples directory.