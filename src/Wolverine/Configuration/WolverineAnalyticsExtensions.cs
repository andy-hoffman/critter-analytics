using Marten;
using Marten.Events.Projections;
using JasperFx.Events.Projections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Exceptions;
using Critter.Analytics.Core.Exporters;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Storage;
using Critter.Analytics.Core.Writers;
using Critter.Analytics.Marten.Projections;
using Critter.Analytics.Wolverine.Handlers;
using Critter.Analytics.Wolverine.Interceptors;
using Critter.Analytics.Wolverine.Messages;
using Critter.Analytics.Wolverine.SideEffects;
using Critter.Analytics.Wolverine.Sagas;
using Wolverine;
using Wolverine.ErrorHandling;

namespace Critter.Analytics.Wolverine.Configuration;

/// <summary>
/// Extension methods for configuring analytics with Wolverine/Marten native functionality
/// This is the recommended way to set up analytics to avoid Task.Run and use proper side effects
/// </summary>
public static class WolverineAnalyticsExtensions
{
  /// <summary>
  /// Adds analytics services using Wolverine-native patterns (side effects, message bus, projections)
  /// This is the preferred method that avoids Task.Run and provides better performance
  /// </summary>
  public static IServiceCollection AddWolverineAnalytics(
    this IServiceCollection services,
    Action<AnalyticsOptionsBuilder>? configure = null)
  {
    // Build configuration
    var builder = new AnalyticsOptionsBuilder();
    configure?.Invoke(builder);
    var options = builder.Build();
    
    // Register the options as singleton for direct injection
    services.AddSingleton(options);
    
    // Also register for IOptions<AnalyticsOptions> pattern
    services.Configure<AnalyticsOptions>(opt =>
    {
      opt.EnableRealTimeExport = options.EnableRealTimeExport;
      opt.EnableEventStreamExport = options.EnableEventStreamExport;
      opt.EnableAggregateExport = options.EnableAggregateExport;
      opt.EnableTimeSeriesExport = options.EnableTimeSeriesExport;
      opt.RealTimeExport = options.RealTimeExport;
      opt.Storage = options.Storage;
      opt.AggregateTypes = options.AggregateTypes;
      opt.TimeSeriesProjections = options.TimeSeriesProjections;
    });

    // Register core analytics services
    RegisterCoreServices(services, options);

    // Register Wolverine-specific services
    RegisterWolverineServices(services);

    return services;
  }

  /// <summary>
  /// Configures Marten to use analytics with native Wolverine patterns
  /// </summary>
  public static StoreOptions UseWolverineAnalytics(
    this StoreOptions martenOptions, 
    IServiceProvider? serviceProvider = null)
  {
    // Register analytics checkpoint document
    martenOptions.Schema.For<AnalyticsExportCheckpoint>()
      .Identity(x => x.Id)
      .Index(x => x.Date)
      .Index(x => x.ShouldTriggerIncrementalExport)
      .Index(x => x.ShouldTriggerFullExport)
      .Index(x => x.LastModified);

    // Register export checkpoint document for state tracking
    martenOptions.Schema.For<ExportCheckpoint>()
      .Index(x => x.ScheduleName)
      .Index(x => x.Timestamp)
      .Index(x => x.EventSequence);

    // Add export trigger projection (inline for immediate processing)
    martenOptions.Projections.Add<AnalyticsExportTriggerProjection>(ProjectionLifecycle.Inline);

    // Add coordinator projection (async for message publishing)
    if (serviceProvider != null)
    {
      // Note: AnalyticsExportCoordinatorProjection doesn't exist in Marten.Events namespace
      // martenOptions.Projections.Add<AnalyticsExportCoordinatorProjection>(ProjectionLifecycle.Async);
    }

    // Configure event store optimizations for analytics
    martenOptions.Events.MetadataConfig.CausationIdEnabled = true;
    martenOptions.Events.MetadataConfig.CorrelationIdEnabled = true;
    martenOptions.Events.MetadataConfig.HeadersEnabled = true;
    
    // Configure for reliable messaging - commented out due to namespace issues
    // martenOptions.Events.StreamIdentity = Marten.Events.StreamIdentity.AsGuid;

    return martenOptions;
  }

  /// <summary>
  /// Configures Wolverine to use analytics with native patterns
  /// </summary>
  public static WolverineOptions UseWolverineAnalytics(
    this WolverineOptions wolverineOptions,
    params System.Reflection.Assembly[] commandAssemblies)
  {
    // Enable durable messaging for analytics reliability
    wolverineOptions.Policies.UseDurableLocalQueues();
    wolverineOptions.Policies.UseDurableOutboxOnAllSendingEndpoints();
    
    // Note: Scheduled messaging is built-in, no configuration needed

    // Register all analytics message handlers
    wolverineOptions.Discovery.IncludeAssembly(typeof(AnalyticsMessageHandlers).Assembly);
    wolverineOptions.Discovery.IncludeType<AnalyticsMessageHandlers>();
    
    // Register saga handlers
    wolverineOptions.Discovery.IncludeType<Sagas.ExportSaga>();
    wolverineOptions.Discovery.IncludeType<Sagas.ExportSagaHandlers>();
    wolverineOptions.Discovery.IncludeType<Sagas.ExportCompensation>();

    // Configure analytics-specific routing
    ConfigureAnalyticsRouting(wolverineOptions);

    // Add analytics middleware to command assemblies if specified
    if (commandAssemblies?.Length > 0)
    {
      wolverineOptions.UseAnalyticsMiddleware(commandAssemblies);
    }

    return wolverineOptions;
  }

  /// <summary>
  /// Builder pattern for fluent analytics configuration
  /// </summary>
  public class AnalyticsOptionsBuilder
  {
    private readonly AnalyticsOptions _options = new();

    public AnalyticsOptionsBuilder EnableRealTimeExport(bool enabled = true)
    {
      _options.EnableRealTimeExport = enabled;
      return this;
    }

    public AnalyticsOptionsBuilder EnableEventStreamExport(bool enabled = true)
    {
      _options.EnableEventStreamExport = enabled;
      return this;
    }

    public AnalyticsOptionsBuilder EnableAggregateExport(bool enabled = true)
    {
      _options.EnableAggregateExport = enabled;
      return this;
    }

    public AnalyticsOptionsBuilder EnableTimeSeriesExport(bool enabled = true)
    {
      _options.EnableTimeSeriesExport = enabled;
      return this;
    }

    public AnalyticsOptionsBuilder WithRealTimeOptions(Action<RealTimeExportOptions> configure)
    {
      configure(_options.RealTimeExport);
      return this;
    }

    public AnalyticsOptionsBuilder WithStorage(Action<StorageOptions> configure)
    {
      configure(_options.Storage);
      return this;
    }

    public AnalyticsOptionsBuilder IncludeAggregateTypes(params Type[] types)
    {
      _options.AggregateTypes.AddRange(types);
      return this;
    }

    public AnalyticsOptionsBuilder IncludeTimeSeriesProjections(params Type[] projectionTypes)
    {
      _options.TimeSeriesProjections.AddRange(projectionTypes);
      return this;
    }

    public AnalyticsOptions Build() => _options;
  }

  private static void RegisterCoreServices(IServiceCollection services, AnalyticsOptions options)
  {
    // Add memory cache for state tracking
    services.AddMemoryCache();
    
    // Register improved channel buffer with Wolverine integration
    services.AddSingleton<IEventBuffer, ChannelEventBuffer>();

    // Register durable export state tracker using Marten
    services.AddScoped<IExportStateTracker, Critter.Analytics.Marten.Tracking.MartenExportStateTracker>();

    // Register storage provider based on configuration
    services.AddSingleton<IStorageProvider>(sp =>
    {
      var logger = sp.GetRequiredService<ILogger<LocalFileStorageProvider>>();
      return new LocalFileStorageProvider(
        logger,
        options.Storage?.BasePath ?? "/tmp/analytics",
        "analytics"); // Remove FilePrefix - not available on StorageOptions
    });

    // Register exporters
    services.AddScoped<IEventStreamExporter, EventStreamExporter>();
    services.AddScoped<IAggregateExporter, GenericAggregateExporter>();
    services.AddScoped<ITimeSeriesExporter, SimpleTimeSeriesExporter>();

    // Register supporting services
    services.AddScoped<AggregateQuery>();
    services.AddScoped<EventQuery>();
    services.AddScoped<SnapshotBuilder>();
    services.AddScoped<TypeDiscoveryService>();
    services.AddScoped<IParquetWriter, BasicParquetWriter>();

    // Register analytics metrics - using the comprehensive metrics implementation
    services.AddSingleton<Critter.Analytics.Core.Monitoring.AnalyticsMetrics>();
    services.AddSingleton<IAnalyticsMetrics>(sp => 
      new Critter.Analytics.Core.Monitoring.IAnalyticsMetricsAdapter(
        sp.GetRequiredService<Critter.Analytics.Core.Monitoring.AnalyticsMetrics>()));
  }

  private static void RegisterWolverineServices(IServiceCollection services)
  {
    // Register Wolverine-specific analytics services
    services.AddScoped<AnalyticsSideEffectInterceptor>();
    services.AddScoped<AnalyticsMiddleware>();
    
    // Register message handlers
    services.AddScoped<AnalyticsMessageHandlers>();
    services.AddScoped<ExportCoordinatorHandlers>();
    
    // Register saga handlers
    services.AddScoped<Sagas.ExportSaga>();
    services.AddScoped<Sagas.ExportSagaHandlers>();
    services.AddScoped<Sagas.ExportCompensation>();
    
    // Register handler dependencies
    services.AddScoped<RunFullExportHandler>();
    services.AddScoped<RunIncrementalExportHandler>();
  }

  private static void ConfigureAnalyticsRouting(WolverineOptions wolverineOptions)
  {
    // Configure local queues for analytics processing with controlled parallelism
    wolverineOptions.Policies.UseDurableLocalQueues();

    // Configure global error handling and retry policies using Wolverine's built-in capabilities
    ConfigureGlobalErrorPolicies(wolverineOptions);

    // Configure specific message routing to local queues with proper settings
    wolverineOptions.PublishMessage<ProcessBufferedEvents>()
      .ToLocalQueue("analytics-batch-processing");
      
    wolverineOptions.PublishMessage<Handlers.TriggerIncrementalExport>()
      .ToLocalQueue("analytics-exports");
      
    wolverineOptions.PublishMessage<RunFullExportCommand>()
      .ToLocalQueue("analytics-exports");
      
    wolverineOptions.PublishMessage<RunIncrementalExportCommand>()
      .ToLocalQueue("analytics-exports");
    
    // Configure saga message routing
    wolverineOptions.PublishMessage<StartExport>()
      .ToLocalQueue("analytics-saga");
      
    wolverineOptions.PublishMessage<ExportStarted>()
      .ToLocalQueue("analytics-saga");
      
    wolverineOptions.PublishMessage<Messages.ComponentExportCompleted>()
      .ToLocalQueue("analytics-saga");
      
    wolverineOptions.PublishMessage<ComponentExportFailed>()
      .ToLocalQueue("analytics-saga");
    
    // Configure local queue settings
    wolverineOptions.LocalQueue("analytics-batch-processing")
      .MaximumParallelMessages(Environment.ProcessorCount)
      .UseDurableInbox();
      
    wolverineOptions.LocalQueue("analytics-exports")
      .MaximumParallelMessages(2) // Limit export parallelization
      .UseDurableInbox()
      .CircuitBreaker(cb =>
      {
        // Circuit breaker for export operations
        cb.MinimumThreshold = 5; // Minimum failures before evaluating
        cb.PauseTime = TimeSpan.FromMinutes(5); // How long to pause when circuit opens
        cb.TrackingPeriod = TimeSpan.FromMinutes(10); // Time window for tracking failures
        cb.FailurePercentageThreshold = 50; // Percentage of failures to trip circuit
        
        // Include exceptions that should trigger circuit breaker
        cb.Include<StorageException>();
        cb.Include<NetworkException>();
        cb.Include<TimeoutException>();
        cb.Include<System.IO.IOException>();
        
        // Exclude exceptions that shouldn't trigger circuit breaker
        cb.Exclude<ConfigurationException>();
        cb.Exclude<SecurityException>();
        cb.Exclude<ArgumentException>();
      });
    
    // Configure saga processing queue
    wolverineOptions.LocalQueue("analytics-saga")
      .MaximumParallelMessages(1) // Process sagas sequentially for consistency
      .UseDurableInbox();
  }

  /// <summary>
  /// Configure global error handling policies for analytics operations
  /// </summary>
  private static void ConfigureGlobalErrorPolicies(WolverineOptions wolverineOptions)
  {
    // Configure global retry policies for common transient exceptions
    wolverineOptions.Policies.OnException<StorageException>()
      .RetryWithCooldown(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1));
    
    wolverineOptions.Policies.OnException<NetworkException>()
      .RetryWithCooldown(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
    
    wolverineOptions.Policies.OnException<TimeoutException>()
      .ScheduleRetry(TimeSpan.FromSeconds(5));
    
    wolverineOptions.Policies.OnException<System.IO.IOException>()
      .RetryWithCooldown(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1));
    
    wolverineOptions.Policies.OnException<RateLimitException>()
      .ScheduleRetry(TimeSpan.FromSeconds(30));
    
    // Move permanent failures to error queue immediately
    wolverineOptions.Policies.OnException<ConfigurationException>()
      .MoveToErrorQueue();
    
    wolverineOptions.Policies.OnException<SecurityException>()
      .MoveToErrorQueue();
    
    wolverineOptions.Policies.OnException<ArgumentException>()
      .MoveToErrorQueue();
    
    wolverineOptions.Policies.OnException<InvalidOperationException>()
      .MoveToErrorQueue();
  }
}

/// <summary>
/// No-op implementation of analytics metrics for when a real implementation isn't available
/// </summary>
internal class NoOpAnalyticsMetrics : IAnalyticsMetrics
{
  public void IncrementCounter(string name, Dictionary<string, object>? tags = null) { }
  public void IncrementCounter(string name, long value, Dictionary<string, object>? tags = null) { }
  public void RecordHistogram(string name, double value, Dictionary<string, object>? tags = null) { }
  public void SetGauge(string name, double value, Dictionary<string, object>? tags = null) { }
  public void RecordDuration(string name, double milliseconds, Dictionary<string, object>? tags = null) { }
}

/// <summary>
/// Exception thrown when storage operations fail
/// </summary>
public class StorageException : Exception
{
  public StorageException(string message, Exception? innerException = null)
    : base(message, innerException)
  {
  }
}