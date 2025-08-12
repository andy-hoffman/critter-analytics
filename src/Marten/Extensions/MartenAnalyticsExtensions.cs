using Marten;
using Microsoft.Extensions.DependencyInjection;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Marten.Interceptors;

namespace Critter.Analytics.Marten.Extensions;

/// <summary>
/// Extensions for integrating analytics with Marten
/// </summary>
public static class MartenAnalyticsExtensions
{
  /// <summary>
  /// Adds analytics event capture to Marten configuration
  /// NOTE: Event capture is now handled by AnalyticsEventCaptureSideEffect in Wolverine
  /// </summary>
  [Obsolete("Event capture is now handled by AnalyticsEventCaptureSideEffect. Configure through Wolverine instead.")]
  public static StoreOptions AddAnalyticsCapture(this StoreOptions options, IServiceProvider serviceProvider)
  {
    // This method is deprecated - event capture is handled by Wolverine side effects
    return options;
  }

  /// <summary>
  /// Adds analytics event capture to Marten configuration with custom configuration
  /// NOTE: Event capture is now handled by AnalyticsEventCaptureSideEffect in Wolverine
  /// </summary>
  [Obsolete("Event capture is now handled by AnalyticsEventCaptureSideEffect. Configure through Wolverine instead.")]
  public static StoreOptions AddAnalyticsCapture(this StoreOptions options, IServiceProvider serviceProvider, Action<EventFilterConfiguration> configureFilter)
  {
    // Configure event filtering if provided
    if (configureFilter != null)
    {
      var filterService = serviceProvider.GetRequiredService<EventFilterService>();
      var filterConfig = new EventFilterConfiguration();
      configureFilter(filterConfig);
      filterService.UpdateConfiguration(filterConfig);
    }

    return options;
  }

  /// <summary>
  /// Registers analytics services with dependency injection
  /// </summary>
  public static IServiceCollection AddMartenAnalytics(this IServiceCollection services)
  {
    services.AddSingleton<EventFilterService>();
    services.AddSingleton<EventEnricher>();
    // AnalyticsEventInterceptor removed - event capture handled by Wolverine side effects

    return services;
  }
}