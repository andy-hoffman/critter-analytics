namespace Critter.Analytics.Core.Configuration.Profiles
{
  /// <summary>
  /// Production environment configuration profile with high-performance, resilient settings
  /// </summary>
  public class ProductionProfile : ConfigurationProfile
  {
    public override EnvironmentType Environment => EnvironmentType.Production;
    public override string Name => "Production";
    public override string Description => "High-performance, resilient configuration optimized for production workloads";

    public override void Configure(AnalyticsOptionsBuilder builder)
    {
      builder
        // Production cloud storage with full resilience
        .WithStorage(storage => storage
          .UseS3(s3 => s3
            .WithBucket(GetRequiredEnvironmentVariable("ANALYTICS_S3_BUCKET"))
            .WithPrefix("prod/")
            .WithRegion(GetEnvironmentVariable("AWS_REGION", "us-east-1")))
          .ConfigureAdvanced(storageOpts =>
          {
            storageOpts.MaxRetryAttempts = 5;
            storageOpts.RetryDelay = TimeSpan.FromSeconds(1);
            storageOpts.Timeout = TimeSpan.FromMinutes(10);
            storageOpts.MaxConcurrentUploads = 5;
            storageOpts.EnableMultipartUpload = true;
            storageOpts.PartSize = 50 * 1024 * 1024; // 50MB for optimal throughput
            storageOpts.BufferSize = 1024 * 1024; // 1MB buffer
          }))
        
        .ConfigureAdvanced(opts => 
        {
          opts.TestMode = false;
          opts.EnableEventStreamExport = true;
          opts.EnableAggregateExport = true;
          opts.EnableTimeSeriesExport = true;
          opts.TrackExportState = true;
        })
        
        // Production schedules optimized for performance
        .AddSchedule("prod-incremental-frequent", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromMinutes(5))
          .WithLookback(TimeSpan.FromMinutes(10))
          .IncludeEventStreams())
        
        .AddSchedule("prod-incremental-hourly", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromHours(1))
          .WithLookback(TimeSpan.FromHours(2))
          .IncludeAggregates()
          .IncludeTimeSeries())
        
        .AddSchedule("prod-full-daily", schedule => schedule
          .AsFull()
          .At(new TimeOnly(2, 0)) // 2 AM during low usage
          .WithLookback(TimeSpan.FromMinutes(5))
          .IncludeAll())
        
        .AddSchedule("prod-full-weekly", schedule => schedule
          .AsFull()
          .WeeklyOn(DayOfWeek.Sunday)
          .At(new TimeOnly(3, 0))
          .WithLookback(TimeSpan.FromMinutes(5))
          .IncludeAll())
        
        // High-performance real-time export
        .EnableRealTimeExport(realTime =>
        {
          realTime.BufferSize = 100000;
          realTime.BatchSize = 5000;
          realTime.FlushInterval = TimeSpan.FromMinutes(1);
          realTime.MaxBatchAge = TimeSpan.FromMinutes(3);
          realTime.OptimalFileSize = 100 * 1024 * 1024; // 100MB for optimal query performance
          realTime.MaxConcurrentWrites = 5;
          realTime.BackpressureThresholdPercent = 85;
          realTime.BackpressureCooldownPeriod = TimeSpan.FromMinutes(1);
          realTime.EnableDeduplication = true;
          realTime.DeduplicationWindowSize = 50000;
          realTime.DeduplicationTimeWindow = TimeSpan.FromHours(1);
        })
        
        // High-performance settings with full resilience
        .WithPerformance(perf => perf
          .WithMaxParallelExports(System.Environment.ProcessorCount)
          .WithQueryBatchSize(25000)
          .EnableCircuitBreaker(cb =>
          {
            cb.FailureThreshold = 10;
            cb.TimeoutDuration = TimeSpan.FromMinutes(5);
            cb.ResetTimeout = TimeSpan.FromMinutes(15);
            cb.SamplingDuration = TimeSpan.FromMinutes(2);
          })
          .EnableBackpressure(bp =>
          {
            bp.ThresholdPercent = 80;
            bp.CooldownPeriod = TimeSpan.FromMinutes(1);
            bp.MaxQueueSize = 200000;
          })
          .ConfigureAdvanced(perfOpts =>
          {
            perfOpts.QueryTimeout = TimeSpan.FromMinutes(10);
            perfOpts.ExportTimeout = TimeSpan.FromMinutes(30);
            perfOpts.MaxMemoryUsageBytes = 4L * 1024 * 1024 * 1024; // 4GB
            perfOpts.MaxDatabaseConnections = 20;
            perfOpts.MaxRetryAttempts = 5;
            perfOpts.RetryBaseDelay = TimeSpan.FromSeconds(2);
            perfOpts.EnablePerformanceCounters = true;
          }))
        
        // Advanced event filtering for production
        .WithEventFilter(filter =>
        {
          // Example: exclude sensitive events in production
          filter.ExcludeEventTypes.AddRange(new[]
          {
            "*Password*",
            "*Secret*", 
            "*Key*",
            "*Token*",
            "*Credential*"
          });
          
          // Production security: exclude internal system events
          filter.ExcludeAggregateTypes.AddRange(new[]
          {
            "System.*",
            "Internal.*"
          });
        })
        
        // Production aggregate export settings
        .WithAggregateExport(aggregate =>
        {
          aggregate.BatchSize = 10000;
          aggregate.MaxParallelQueries = 5;
          aggregate.QueryTimeout = TimeSpan.FromMinutes(5);
          aggregate.MaxMemoryUsageBytes = 2L * 1024 * 1024 * 1024; // 2GB
          aggregate.EnableCompression = true;
          aggregate.CompressionLevel = 6; // Balanced compression
          aggregate.EnableChangeTracking = true;
          aggregate.ChangeTrackingFields.AddRange(new[] { "LastModified", "Version" });
          aggregate.RetainSnapshots = true;
          aggregate.SnapshotRetentionDays = 90; // 3 months
          aggregate.MaxSnapshotsPerAggregate = 50;
          aggregate.EnablePartitioning = true;
          aggregate.PartitionField = "CreatedDate";
          aggregate.PartitionsPerFile = 100;
          aggregate.EnableDeduplication = true;
          aggregate.DeduplicationFields.AddRange(new[] { "Id", "Version" });
          aggregate.EnableSchemaEvolution = true;
          aggregate.SchemaEvolutionStrategy = SchemaEvolutionStrategy.AddColumns;
          aggregate.SchemaVersionField = "SchemaVersion";
        });
    }

    public override void ValidateForEnvironment(AnalyticsOptions options)
    {
      base.ValidateForEnvironment(options);

      // Production-specific validations
      if (options.Storage.Provider == StorageProvider.Local)
      {
        throw new InvalidOperationException("Production profile cannot use local storage - must use cloud storage for scalability and durability");
      }

      if (options.TestMode)
      {
        throw new InvalidOperationException("Production profile cannot use test mode");
      }

      if (!options.Performance.EnableCircuitBreaker || !options.Performance.EnableBackpressure)
      {
        throw new InvalidOperationException("Production profile must enable circuit breaker and backpressure for resilience");
      }

      if (!options.TrackExportState)
      {
        throw new InvalidOperationException("Production profile must track export state for resumability");
      }

      // Ensure production has adequate resilience
      if (options.Storage.MaxRetryAttempts < 3)
      {
        throw new InvalidOperationException("Production profile must have at least 3 retry attempts for storage operations");
      }

      if (options.Performance.CircuitBreaker.FailureThreshold < 5)
      {
        throw new InvalidOperationException("Production profile should have higher circuit breaker threshold to avoid false positives");
      }

      // Memory and performance validations
      var totalMemoryEstimate = options.Performance.MaxParallelExports * 
                               options.Performance.QueryBatchSize * 1024;

      if (totalMemoryEstimate > options.Performance.MaxMemoryUsageBytes * 0.8)
      {
        throw new InvalidOperationException("Production profile memory configuration may cause resource exhaustion");
      }

      // Security validations
      if (options.EventFilter == null || 
          (!options.EventFilter.ExcludeEventTypes.Any() && !options.EventFilter.IncludeEventTypes.Any()))
      {
        throw new InvalidOperationException("Production profile should have event filtering configured for security");
      }

      // Performance requirements
      if (options.RealTimeExport.OptimalFileSize < 50 * 1024 * 1024) // 50MB
      {
        throw new InvalidOperationException("Production profile should use larger file sizes for optimal query performance");
      }

      if (options.Performance.QueryBatchSize < 10000)
      {
        throw new InvalidOperationException("Production profile should use larger batch sizes for optimal throughput");
      }
    }

    private static string GetRequiredEnvironmentVariable(string name)
    {
      var value = System.Environment.GetEnvironmentVariable(name);
      if (string.IsNullOrEmpty(value))
      {
        throw new InvalidOperationException($"Required environment variable '{name}' is not set for production profile");
      }
      return value;
    }

    private static string GetEnvironmentVariable(string name, string defaultValue)
    {
      return System.Environment.GetEnvironmentVariable(name) ?? defaultValue;
    }
  }
}