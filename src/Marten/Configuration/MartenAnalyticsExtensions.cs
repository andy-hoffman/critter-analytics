using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Monitoring;
using Critter.Analytics.Marten.Subscriptions;

namespace Critter.Analytics.Marten.Configuration;

/// <summary>
/// Extension methods for configuring Marten with analytics support
/// </summary>
public static class MartenAnalyticsExtensions
{
  /// <summary>
  /// Add analytics support to Marten with event subscription
  /// </summary>
  public static void AddAnalytics(
    this StoreOptions martenOptions, 
    AnalyticsOptions analyticsOptions,
    IServiceProvider serviceProvider)
  {
    if (analyticsOptions == null)
    {
      throw new ArgumentNullException(nameof(analyticsOptions));
    }
    
    // Only register subscription if real-time export is enabled
    if (!analyticsOptions.EnableRealTimeExport)
    {
      return;
    }
    
    // Create the subscription with dependencies from DI
    var buffer = serviceProvider.GetRequiredService<IEventBuffer>();
    var logger = serviceProvider.GetRequiredService<ILogger<AnalyticsEventSubscription>>();
    var metrics = serviceProvider.GetRequiredService<IAnalyticsMetrics>();
    
    var subscription = new AnalyticsEventSubscription(
      buffer,
      logger,
      metrics,
      analyticsOptions.RealTimeExport.IncludeHeaders);
    
    // Register the subscription with Marten
    martenOptions.Projections.Subscribe(subscription, options =>
    {
      // Configure subscription options
      if (analyticsOptions.RealTimeExport.SubscriptionBatchSize > 0)
      {
        options.Options.BatchSize = analyticsOptions.RealTimeExport.SubscriptionBatchSize;
      }
      
      // Start from current position by default
      options.Options.SubscribeFromPresent();
    });
    
    // Configure daemon lock ID
    if (analyticsOptions.RealTimeExport.DaemonLockId > 0)
    {
      martenOptions.Projections.DaemonLockId = analyticsOptions.RealTimeExport.DaemonLockId;
    }
    
    // Add export state tracking document if configured
    if (analyticsOptions.TrackExportState)
    {
      martenOptions.Schema.For<ExportCheckpoint>()
        .Index(x => x.ScheduleName)
        .Index(x => x.Timestamp);
    }
  }
  
  /// <summary>
  /// Simplified overload that uses analytics options from DI
  /// </summary>
  public static void AddAnalytics(this StoreOptions martenOptions, IServiceProvider serviceProvider)
  {
    var analyticsOptions = serviceProvider.GetService<AnalyticsOptions>();
    if (analyticsOptions == null)
    {
      throw new InvalidOperationException(
        "AnalyticsOptions not found in service provider. " +
        "Call AddMartenAnalytics() on IServiceCollection first.");
    }
    
    martenOptions.AddAnalytics(analyticsOptions, serviceProvider);
  }
}