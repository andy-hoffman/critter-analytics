namespace Critter.Analytics.Core.Configuration.Profiles
{
  /// <summary>
  /// Staging environment configuration profile with production-like settings but more conservative limits
  /// </summary>
  public class StagingProfile : ConfigurationProfile
  {
    public override EnvironmentType Environment => EnvironmentType.Staging;
    public override string Name => "Staging";
    public override string Description => "Production-like configuration with conservative limits for testing and validation";

    public override void Configure(AnalyticsOptionsBuilder builder)
    {
      builder
        // Cloud storage configuration (example for S3, should be configured via environment)
        .WithStorage(storage => storage
          .UseS3(s3 => s3
            .WithBucket(GetEnvironmentVariable("ANALYTICS_S3_BUCKET", "staging-analytics"))
            .WithPrefix("staging/")
            .WithRegion(GetEnvironmentVariable("AWS_REGION", "us-east-1")))
          .ConfigureAdvanced(storageOpts =>
          {
            storageOpts.MaxRetryAttempts = 3;
            storageOpts.RetryDelay = TimeSpan.FromSeconds(2);
            storageOpts.Timeout = TimeSpan.FromMinutes(5);
            storageOpts.MaxConcurrentUploads = 3;
            storageOpts.EnableMultipartUpload = true;
            storageOpts.PartSize = 10 * 1024 * 1024; // 10MB
          }))
        
        .ConfigureAdvanced(opts => 
        {
          opts.TestMode = false;
          opts.EnableEventStreamExport = true;
          opts.EnableAggregateExport = true;
          opts.EnableTimeSeriesExport = true;
          opts.TrackExportState = true;
        })
        
        // Staging-appropriate schedules
        .AddSchedule("staging-incremental", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromMinutes(15))
          .WithLookback(TimeSpan.FromMinutes(30))
          .IncludeEventStreams()
          .IncludeAggregates()
          .IncludeTimeSeries())
        
        .AddSchedule("staging-daily", schedule => schedule
          .AsFull()
          .At(new TimeOnly(1, 0)) // 1 AM
          .WithLookback(TimeSpan.FromMinutes(5))
          .IncludeAll())
        
        // Real-time export with moderate settings
        .EnableRealTimeExport(realTime =>
        {
          realTime.BufferSize = 10000;
          realTime.BatchSize = 1000;
          realTime.FlushInterval = TimeSpan.FromMinutes(2);
          realTime.MaxBatchAge = TimeSpan.FromMinutes(5);
          realTime.OptimalFileSize = 25 * 1024 * 1024; // 25MB
          realTime.MaxConcurrentWrites = 2;
          realTime.BackpressureThresholdPercent = 80;
          realTime.EnableDeduplication = true;
          realTime.DeduplicationWindowSize = 10000;
          realTime.DeduplicationTimeWindow = TimeSpan.FromMinutes(10);
        })
        
        // Moderate performance settings
        .WithPerformance(perf => perf
          .WithMaxParallelExports(3)
          .WithQueryBatchSize(5000)
          .EnableCircuitBreaker(cb =>
          {
            cb.FailureThreshold = 5;
            cb.TimeoutDuration = TimeSpan.FromMinutes(2);
            cb.ResetTimeout = TimeSpan.FromMinutes(10);
            cb.SamplingDuration = TimeSpan.FromMinutes(5);
          })
          .EnableBackpressure(bp =>
          {
            bp.ThresholdPercent = 75;
            bp.CooldownPeriod = TimeSpan.FromMinutes(2);
            bp.MaxQueueSize = 50000;
          })
          .ConfigureAdvanced(perfOpts =>
          {
            perfOpts.QueryTimeout = TimeSpan.FromMinutes(5);
            perfOpts.ExportTimeout = TimeSpan.FromMinutes(15);
            perfOpts.MaxMemoryUsageBytes = 1024 * 1024 * 1024; // 1GB
            perfOpts.MaxDatabaseConnections = 10;
            perfOpts.MaxRetryAttempts = 3;
            perfOpts.RetryBaseDelay = TimeSpan.FromSeconds(5);
            perfOpts.EnablePerformanceCounters = true;
          }));
    }

    public override void ValidateForEnvironment(AnalyticsOptions options)
    {
      base.ValidateForEnvironment(options);

      // Staging-specific validations
      if (options.Storage.Provider == StorageProvider.Local)
      {
        throw new InvalidOperationException("Staging profile should not use local storage - use cloud storage for realistic testing");
      }

      if (options.TestMode)
      {
        throw new InvalidOperationException("Staging profile should not use test mode - it should match production behavior");
      }

      if (!options.Performance.EnableCircuitBreaker || !options.Performance.EnableBackpressure)
      {
        throw new InvalidOperationException("Staging profile should enable circuit breaker and backpressure to test production resilience patterns");
      }

      if (options.Performance.MaxParallelExports > 5)
      {
        throw new InvalidOperationException("Staging profile should limit parallel exports to avoid overwhelming staging infrastructure");
      }

      if (options.RealTimeExport.MaxConcurrentWrites > 3)
      {
        throw new InvalidOperationException("Staging profile should limit concurrent writes for resource conservation");
      }

      // Ensure reasonable limits for staging
      var totalMemoryEstimate = options.Performance.MaxParallelExports * 
                               options.Performance.QueryBatchSize * 1024; // 1KB per record estimate

      if (totalMemoryEstimate > options.Performance.MaxMemoryUsageBytes)
      {
        throw new InvalidOperationException("Staging profile memory configuration may cause resource exhaustion");
      }
    }

    private static string GetEnvironmentVariable(string name, string defaultValue)
    {
      return System.Environment.GetEnvironmentVariable(name) ?? defaultValue;
    }
  }
}