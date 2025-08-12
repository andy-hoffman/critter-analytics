namespace Critter.Analytics.Core.Configuration.Profiles
{
  /// <summary>
  /// Testing environment configuration profile with deterministic, fast settings for automated testing
  /// </summary>
  public class TestingProfile : ConfigurationProfile
  {
    public override EnvironmentType Environment => EnvironmentType.Testing;
    public override string Name => "Testing";
    public override string Description => "Optimized for automated testing with deterministic behavior and minimal resource usage";

    public override void Configure(AnalyticsOptionsBuilder builder)
    {
      builder
        // In-memory or local storage for testing isolation
        .WithStorage(storage => storage.UseLocal("./test-analytics-exports")
          .ConfigureAdvanced(storageOpts =>
          {
            storageOpts.MaxRetryAttempts = 1; // Fast failure for tests
            storageOpts.RetryDelay = TimeSpan.FromMilliseconds(100);
            storageOpts.Timeout = TimeSpan.FromSeconds(30);
            storageOpts.MaxConcurrentUploads = 1; // Deterministic behavior
            storageOpts.EnableMultipartUpload = false; // Simpler for testing
          }))
        
        .ConfigureAdvanced(opts => 
        {
          opts.TestMode = true; // Enable synchronous operations
          opts.EnableEventStreamExport = true;
          opts.EnableAggregateExport = true;
          opts.EnableTimeSeriesExport = true;
          opts.TrackExportState = true;
        })
        
        // Fast, deterministic schedules for testing
        .AddSchedule("test-incremental", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromSeconds(5)) // Very fast for tests
          .WithLookback(TimeSpan.FromSeconds(10))
          .IncludeEventStreams()
          .IncludeAggregates())
        
        // Minimal real-time export settings
        .EnableRealTimeExport(realTime =>
        {
          realTime.BufferSize = 100; // Small buffer for predictable behavior
          realTime.BatchSize = 10;
          realTime.FlushInterval = TimeSpan.FromSeconds(1); // Fast flush for tests
          realTime.MaxBatchAge = TimeSpan.FromSeconds(2);
          realTime.OptimalFileSize = 1024; // 1KB for minimal files
          realTime.MaxConcurrentWrites = 1; // Single-threaded for determinism
          realTime.BackpressureThresholdPercent = 90; // High threshold
          realTime.EnableDeduplication = false; // Disabled for simplicity
        })
        
        // Minimal performance settings optimized for speed
        .WithPerformance(perf => perf
          .WithMaxParallelExports(1) // Single-threaded for determinism
          .WithQueryBatchSize(100) // Small batches for fast tests
          .DisableCircuitBreaker() // No retries/delays in tests
          .DisableBackpressure()   // No throttling in tests
          .ConfigureAdvanced(perfOpts =>
          {
            perfOpts.QueryTimeout = TimeSpan.FromSeconds(10);
            perfOpts.ExportTimeout = TimeSpan.FromSeconds(30);
            perfOpts.MaxMemoryUsageBytes = 50 * 1024 * 1024; // 50MB
            perfOpts.MaxDatabaseConnections = 2;
            perfOpts.MaxRetryAttempts = 0; // No retries for fast failure
            perfOpts.EnablePerformanceCounters = false; // Reduced overhead
          }))
        
        // Simple aggregate export for testing
        .WithAggregateExport(aggregate =>
        {
          aggregate.BatchSize = 50;
          aggregate.MaxParallelQueries = 1;
          aggregate.QueryTimeout = TimeSpan.FromSeconds(5);
          aggregate.MaxMemoryUsageBytes = 10 * 1024 * 1024; // 10MB
          aggregate.EnableCompression = false; // Faster without compression
          aggregate.EnableChangeTracking = false; // Simplified for tests
          aggregate.RetainSnapshots = false; // No retention for tests
          aggregate.EnablePartitioning = false; // Simplified for tests
          aggregate.EnableDeduplication = false; // Simplified for tests
          aggregate.EnableSchemaEvolution = false; // Simplified for tests
        });
    }

    public override void ValidateForEnvironment(AnalyticsOptions options)
    {
      base.ValidateForEnvironment(options);

      // Testing-specific validations
      if (!options.TestMode)
      {
        throw new InvalidOperationException("Testing profile must enable test mode for deterministic behavior");
      }

      if (options.Storage.Provider != StorageProvider.Local)
      {
        throw new InvalidOperationException("Testing profile should use local storage for test isolation");
      }

      if (options.Performance.MaxParallelExports > 1)
      {
        throw new InvalidOperationException("Testing profile should use single-threaded execution for deterministic results");
      }

      if (options.RealTimeExport.MaxConcurrentWrites > 1)
      {
        throw new InvalidOperationException("Testing profile should use single-threaded writes for deterministic results");
      }

      if (options.Performance.EnableCircuitBreaker || options.Performance.EnableBackpressure)
      {
        throw new InvalidOperationException("Testing profile should disable circuit breaker and backpressure for predictable behavior");
      }

      // Ensure test timeouts are reasonable
      if (options.Performance.QueryTimeout > TimeSpan.FromSeconds(30))
      {
        throw new InvalidOperationException("Testing profile should have short timeouts for fast test execution");
      }

      if (options.RealTimeExport.FlushInterval > TimeSpan.FromSeconds(5))
      {
        throw new InvalidOperationException("Testing profile should have fast flush intervals for predictable test results");
      }

      // Memory constraints for testing
      if (options.Performance.MaxMemoryUsageBytes > 100 * 1024 * 1024) // 100MB
      {
        throw new InvalidOperationException("Testing profile should have low memory limits to avoid test environment issues");
      }

      // Buffer size constraints
      if (options.RealTimeExport.BufferSize > 1000)
      {
        throw new InvalidOperationException("Testing profile should use small buffers for predictable behavior");
      }

      // Batch size constraints
      if (options.Performance.QueryBatchSize > 500)
      {
        throw new InvalidOperationException("Testing profile should use small batch sizes for fast test execution");
      }
    }
  }
}