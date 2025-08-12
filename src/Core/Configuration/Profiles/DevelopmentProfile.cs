namespace Critter.Analytics.Core.Configuration.Profiles
{
  /// <summary>
  /// Development environment configuration profile with developer-friendly settings
  /// </summary>
  public class DevelopmentProfile : ConfigurationProfile
  {
    public override EnvironmentType Environment => EnvironmentType.Development;
    public override string Name => "Development";
    public override string Description => "Optimized for local development with fast feedback and minimal resource usage";

    public override void Configure(AnalyticsOptionsBuilder builder)
    {
      builder
        // Use local storage for development
        .WithStorage(storage => storage.UseLocal("./analytics-exports"))
        
        // Enable test mode for synchronous operations
        .ConfigureAdvanced(opts => 
        {
          opts.TestMode = true;
          opts.EnableEventStreamExport = true;
          opts.EnableAggregateExport = true;
          opts.EnableTimeSeriesExport = false; // Disabled by default in dev
        })
        
        // Quick export schedule for testing
        .AddSchedule("dev-quick", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromMinutes(2))
          .WithLookback(TimeSpan.FromMinutes(5))
          .IncludeEventStreams()
          .IncludeAggregates())
        
        // Enable real-time export with small buffers
        .EnableRealTimeExport(realTime =>
        {
          realTime.BufferSize = 1000;
          realTime.BatchSize = 100;
          realTime.FlushInterval = TimeSpan.FromSeconds(30);
          realTime.MaxBatchAge = TimeSpan.FromMinutes(1);
          realTime.OptimalFileSize = 1024 * 1024; // 1MB
          realTime.MaxConcurrentWrites = 1;
          realTime.EnableDeduplication = false; // Disabled for performance
        })
        
        // Conservative performance settings
        .WithPerformance(perf => perf
          .WithMaxParallelExports(1)
          .WithQueryBatchSize(1000)
          .DisableCircuitBreaker() // Simpler error handling in dev
          .DisableBackpressure()   // Allow easier debugging
          .ConfigureAdvanced(perfOpts =>
          {
            perfOpts.QueryTimeout = TimeSpan.FromMinutes(2);
            perfOpts.ExportTimeout = TimeSpan.FromMinutes(5);
            perfOpts.MaxMemoryUsageBytes = 256 * 1024 * 1024; // 256MB
            perfOpts.MaxDatabaseConnections = 5;
            perfOpts.EnablePerformanceCounters = false; // Reduced overhead
          }));
    }

    public override void ValidateForEnvironment(AnalyticsOptions options)
    {
      base.ValidateForEnvironment(options);

      // Development-specific validations
      if (options.Storage.Provider != StorageProvider.Local)
      {
        throw new InvalidOperationException("Development profile should use local storage for easier debugging");
      }

      if (options.Performance.MaxParallelExports > 2)
      {
        throw new InvalidOperationException("Development profile should limit parallel exports to avoid resource contention");
      }

      if (options.RealTimeExport.BufferSize > 5000)
      {
        throw new InvalidOperationException("Development profile should use smaller buffers for faster iteration");
      }

      // Warn about production features enabled in development
      if (options.Performance.EnableCircuitBreaker || options.Performance.EnableBackpressure)
      {
        throw new InvalidOperationException("Development profile should disable circuit breaker and backpressure for simpler debugging");
      }
    }
  }
}