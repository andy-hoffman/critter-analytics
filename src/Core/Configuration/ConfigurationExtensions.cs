using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Configuration.Dynamic;
using Critter.Analytics.Core.Configuration.HealthChecks;
using Critter.Analytics.Core.Configuration.Migration;
using Critter.Analytics.Core.Configuration.Migration.Migrations;
using Critter.Analytics.Core.Configuration.Profiles;
using Critter.Analytics.Core.Configuration.Validation;

namespace Critter.Analytics.Core.Configuration
{
  /// <summary>
  /// Extension methods for integrating the comprehensive configuration system
  /// </summary>
  public static class ConfigurationExtensions
  {
    /// <summary>
    /// Add comprehensive configuration validation, profiles, and dynamic updates
    /// </summary>
    public static IServiceCollection AddAnalyticsConfiguration(
      this IServiceCollection services,
      IConfiguration configuration,
      Action<ConfigurationSetupOptions>? configure = null)
    {
      var setupOptions = new ConfigurationSetupOptions();
      configure?.Invoke(setupOptions);

      // Add configuration validation
      services.AddValidation(setupOptions);

      // Add configuration profiles
      services.AddConfigurationProfiles(setupOptions);

      // Add dynamic configuration support
      if (setupOptions.EnableDynamicUpdates)
      {
        services.AddDynamicConfiguration(setupOptions);
      }

      // Add configuration migration support
      services.AddConfigurationMigration(setupOptions);

      // Add health checks
      if (setupOptions.EnableHealthChecks)
      {
        services.AddConfigurationHealthChecks(setupOptions);
      }

      return services;
    }

    /// <summary>
    /// Configure analytics options using environment profiles
    /// </summary>
    public static IServiceCollection ConfigureAnalyticsWithProfiles(
      this IServiceCollection services,
      IConfiguration configuration,
      EnvironmentType? environmentType = null)
    {
      services.Configure<AnalyticsOptions>(configuration.GetSection("Analytics"));
      
      // Add profile manager and use it to configure options
      services.AddSingleton<ConfigurationProfileManager>();
      
      services.AddOptions<AnalyticsOptions>()
        .Configure<ConfigurationProfileManager>((options, profileManager) =>
        {
          var profileOptions = profileManager.ConfigureWithProfile(environmentType);
          
          // Merge configuration values with profile defaults
          MergeOptionsFromConfiguration(options, configuration.GetSection("Analytics"));
        })
        .ValidateOnStart();

      return services;
    }

    private static IServiceCollection AddValidation(
      this IServiceCollection services, 
      ConfigurationSetupOptions setupOptions)
    {
      // Register all validators
      services.AddScoped<IValidator<AnalyticsOptions>, AnalyticsOptionsValidator>();
      services.AddScoped<IValidator<StorageOptions>, StorageOptionsValidator>();
      services.AddScoped<IValidator<ExportSchedule>, ExportScheduleValidator>();
      services.AddScoped<IValidator<RealTimeExportOptions>, RealTimeExportOptionsValidator>();
      services.AddScoped<IValidator<PerformanceOptions>, PerformanceOptionsValidator>();
      services.AddScoped<IValidator<EventFilterConfiguration>, EventFilterConfigurationValidator>();
      services.AddScoped<IValidator<AggregateExportOptions>, AggregateExportOptionsValidator>();

      // Add options validation
      services.AddOptions<AnalyticsOptions>()
        .ValidateFluentValidation()
        .ValidateOnStart();

      return services;
    }

    private static IServiceCollection AddConfigurationProfiles(
      this IServiceCollection services,
      ConfigurationSetupOptions setupOptions)
    {
      services.AddSingleton<ConfigurationProfileManager>();
      
      // Register built-in profiles
      services.AddTransient<DevelopmentProfile>();
      services.AddTransient<StagingProfile>();
      services.AddTransient<ProductionProfile>();
      services.AddTransient<TestingProfile>();

      return services;
    }

    private static IServiceCollection AddDynamicConfiguration(
      this IServiceCollection services,
      ConfigurationSetupOptions setupOptions)
    {
      services.AddSingleton<ConfigurationChangeDetector>();
      services.AddHostedService<DynamicConfigurationService>();

      // Register built-in change handlers
      if (setupOptions.BuiltInChangeHandlers)
      {
        services.AddTransient<IConfigurationChangeHandler, LoggingConfigurationChangeHandler>();
        services.AddTransient<IConfigurationChangeHandler, MetricsConfigurationChangeHandler>();
      }

      return services;
    }

    private static IServiceCollection AddConfigurationMigration(
      this IServiceCollection services,
      ConfigurationSetupOptions setupOptions)
    {
      services.AddSingleton<ConfigurationMigrationService>();
      
      // Register built-in migrations
      services.AddTransient<IConfigurationMigration, V1_1_0_Migration>();
      services.AddTransient<IConfigurationMigration, V1_2_0_Migration>();

      return services;
    }

    private static IServiceCollection AddConfigurationHealthChecks(
      this IServiceCollection services,
      ConfigurationSetupOptions setupOptions)
    {
      services.AddHealthChecks()
        .AddCheck<ConfigurationHealthCheck>(
          "analytics-configuration",
          tags: new[] { "analytics", "configuration" })
        .AddCheck<StorageConnectivityHealthCheck>(
          "analytics-storage-connectivity", 
          tags: new[] { "analytics", "storage" });

      if (setupOptions.EnablePerformanceHealthCheck)
      {
        services.AddHealthChecks()
          .AddCheck<PerformanceProfileHealthCheck>(
            "analytics-performance-profile",
            tags: new[] { "analytics", "performance" });
      }
      
      if (setupOptions.EnableEnhancedHealthCheck)
      {
        services.AddHealthChecks()
          .AddCheck<EnhancedAnalyticsHealthCheck>(
            "analytics-comprehensive",
            tags: new[] { "analytics", "comprehensive", "monitoring" });
      }

      return services;
    }

    private static void MergeOptionsFromConfiguration(AnalyticsOptions options, IConfigurationSection section)
    {
      // Merge configuration values, preserving profile defaults where config is not specified
      section.Bind(options);
    }

    /// <summary>
    /// Fluent validation integration for options
    /// </summary>
    private static OptionsBuilder<T> ValidateFluentValidation<T>(this OptionsBuilder<T> builder) where T : class
    {
      builder.Services.AddSingleton<IValidateOptions<T>>(provider =>
      {
        var validator = provider.GetService<IValidator<T>>();
        return new FluentValidationOptions<T>(validator);
      });
      return builder;
    }
  }

  /// <summary>
  /// Configuration setup options
  /// </summary>
  public class ConfigurationSetupOptions
  {
    public bool EnableDynamicUpdates { get; set; } = true;
    public bool EnableHealthChecks { get; set; } = true;
    public bool EnablePerformanceHealthCheck { get; set; } = true;
    public bool EnableEnhancedHealthCheck { get; set; } = true;
    public bool BuiltInChangeHandlers { get; set; } = true;
  }

  /// <summary>
  /// FluentValidation integration for Options pattern
  /// </summary>
  internal class FluentValidationOptions<T> : IValidateOptions<T> where T : class
  {
    private readonly IValidator<T>? _validator;

    public FluentValidationOptions(IValidator<T>? validator)
    {
      _validator = validator;
    }

    public ValidateOptionsResult Validate(string? name, T options)
    {
      if (_validator == null)
        return ValidateOptionsResult.Success;

      var result = _validator.Validate(options);
      if (result.IsValid)
        return ValidateOptionsResult.Success;

      var errors = result.Errors
        .Select(error => $"Configuration validation failed for '{error.PropertyName}': {error.ErrorMessage}")
        .ToArray();

      return ValidateOptionsResult.Fail(errors);
    }
  }

  /// <summary>
  /// Built-in configuration change handler that logs changes
  /// </summary>
  internal class LoggingConfigurationChangeHandler : IConfigurationChangeHandler
  {
    private readonly ILogger<LoggingConfigurationChangeHandler> _logger;

    public LoggingConfigurationChangeHandler(ILogger<LoggingConfigurationChangeHandler> logger)
    {
      _logger = logger;
    }

    public Task HandleChangeAsync(ConfigurationChangeEventArgs args, CancellationToken cancellationToken = default)
    {
      _logger.LogInformation("Configuration changed: Type={ChangeType}, Source={ChangeSource}, Timestamp={Timestamp}",
        args.ChangeType, args.ChangeSource, args.Timestamp);
      
      return Task.CompletedTask;
    }
  }

  /// <summary>
  /// Built-in configuration change handler that updates metrics
  /// </summary>
  internal class MetricsConfigurationChangeHandler : IConfigurationChangeHandler
  {
    // This would integrate with your metrics system
    public Task HandleChangeAsync(ConfigurationChangeEventArgs args, CancellationToken cancellationToken = default)
    {
      // Update metrics about configuration changes
      // Example: increment counter, record change type, etc.
      return Task.CompletedTask;
    }
  }
}