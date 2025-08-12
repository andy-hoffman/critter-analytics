using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Exporters;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Monitoring;
using Critter.Analytics.Core.Storage;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.Configuration;

public static class ServiceCollectionExtensions
{
  public static IServiceCollection AddAnalyticsServices(
    this IServiceCollection services,
    AnalyticsOptions options,
    bool skipHealthChecks = false)
  {
    // Register core services
    services.AddSingleton<IExportStateTracker, InMemoryStateTracker>();
    
    services.AddSingleton<IEventBuffer>(sp =>
      new ChannelEventBuffer(
        options.RealTimeExport?.BufferSize ?? 10000,
        BufferFullStrategy.DropOldest,
        sp.GetRequiredService<ILogger<ChannelEventBuffer>>()));
    
    // Register storage provider - for now just local file system
    services.AddSingleton<IStorageProvider>(sp =>
      new LocalFileStorageProvider(
        sp.GetRequiredService<ILogger<LocalFileStorageProvider>>(),
        options.Storage?.BasePath ?? "/tmp/analytics",
        ""));
    
    // Register exporters
    services.AddScoped<IEventStreamExporter, EventStreamExporter>();
    services.AddScoped<IAggregateExporter, GenericAggregateExporter>();
    services.AddScoped<ITimeSeriesExporter, SimpleTimeSeriesExporter>();
    
    // Register supporting services
    services.AddScoped<AggregateQuery>();
    services.AddScoped<EventQuery>();
    services.AddScoped<SnapshotBuilder>();
    services.AddScoped<TypeDiscoveryService>();
    services.AddScoped<IParquetWriter, OptimizedParquetWriter>();
    
    // Register monitoring and metrics services
    RegisterMonitoringServices(services, options, skipHealthChecks);
    
    return services;
  }

  /// <summary>
  /// Registers monitoring services including metrics and health checks
  /// </summary>
  private static void RegisterMonitoringServices(IServiceCollection services, AnalyticsOptions options, bool skipHealthChecks = false)
  {
    // Register metrics services
    services.AddSingleton<AnalyticsMetrics>();
    services.AddSingleton<IAnalyticsMetrics>(sp => 
      new IAnalyticsMetricsAdapter(sp.GetRequiredService<AnalyticsMetrics>()));
    
    // Register .NET metrics infrastructure if not already registered
    // Note: In production, this would typically be registered by OpenTelemetry or similar
    services.AddSingleton<IMeterFactory>(sp => 
      sp.GetService<IMeterFactory>() ?? new DefaultMeterFactory());
    
    // Only register health checks if not skipped (e.g., for testing)
    if (!skipHealthChecks)
    {
      // Register health check services
      services.AddSingleton<BufferHealthCheck>();
      services.AddSingleton<StorageHealthCheck>();
      services.AddSingleton<ExportHealthCheck>();
      services.AddSingleton<AnalyticsSystemHealthCheck>();
      
      // Register health checks with the built-in health check service
      services.AddHealthChecks()
        .AddCheck<BufferHealthCheck>("analytics-buffer", HealthStatus.Degraded, new[] { "analytics", "buffer" })
        .AddCheck<StorageHealthCheck>("analytics-storage", HealthStatus.Unhealthy, new[] { "analytics", "storage" })
        .AddCheck<ExportHealthCheck>("analytics-exports", HealthStatus.Degraded, new[] { "analytics", "exports" })
        .AddCheck<AnalyticsSystemHealthCheck>("analytics-system", HealthStatus.Unhealthy, new[] { "analytics", "system" });
    }
  }
}