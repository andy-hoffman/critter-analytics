using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Dynamic
{
  /// <summary>
  /// Service for managing dynamic configuration updates at runtime
  /// </summary>
  public class DynamicConfigurationService : IHostedService, IDisposable
  {
    private readonly IOptionsMonitor<AnalyticsOptions> _optionsMonitor;
    private readonly IServiceProvider _serviceProvider;
    private readonly IValidator<AnalyticsOptions> _validator;
    private readonly ConfigurationChangeDetector _changeDetector;
    private readonly ILogger<DynamicConfigurationService> _logger;
    
    private IDisposable? _changeSubscription;
    private AnalyticsOptions? _lastConfiguration;
    private readonly object _lockObject = new();
    private Task? _currentProcessingTask;

    public DynamicConfigurationService(
      IOptionsMonitor<AnalyticsOptions> optionsMonitor,
      IServiceProvider serviceProvider,
      IValidator<AnalyticsOptions> validator,
      ConfigurationChangeDetector changeDetector,
      ILogger<DynamicConfigurationService> logger)
    {
      _optionsMonitor = optionsMonitor;
      _serviceProvider = serviceProvider;
      _validator = validator;
      _changeDetector = changeDetector;
      _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
      _logger.LogInformation("Starting dynamic configuration service");
      
      // Initialize with current configuration
      _lastConfiguration = _optionsMonitor.CurrentValue;
      
      // Subscribe to configuration changes
      _changeSubscription = _optionsMonitor.OnChange(OnConfigurationChanged);
      
      _logger.LogInformation("Dynamic configuration service started");
      return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
      _logger.LogInformation("Stopping dynamic configuration service");
      _changeSubscription?.Dispose();
      return Task.CompletedTask;
    }

    private void OnConfigurationChanged(AnalyticsOptions newOptions, string? name)
    {
      lock (_lockObject)
      {
        try
        {
          if (_lastConfiguration == null)
          {
            _lastConfiguration = newOptions;
            return;
          }

          // Validate new configuration
          var validationResult = _validator.Validate(newOptions);
          if (!validationResult.IsValid)
          {
            var errors = string.Join("; ", validationResult.Errors.Select(e => e.ErrorMessage));
            _logger.LogError("Configuration change rejected due to validation errors: {Errors}", errors);
            return;
          }

          // Detect specific changes
          var changeResult = _changeDetector.DetectChanges(_lastConfiguration, newOptions);
          
          if (!changeResult.HasChanges)
          {
            _logger.LogDebug("No significant configuration changes detected");
            return;
          }

          _logger.LogInformation("Configuration changes detected: {ChangeCount} changes, impact: {Impact}, restart required: {RequiresRestart}",
            changeResult.Changes.Count, changeResult.HighestImpact, changeResult.RequiresRestart);

          // Log individual changes
          foreach (var change in changeResult.Changes)
          {
            _logger.LogInformation("Configuration change: {Path} - {Description} (Impact: {Impact}, Restart: {RequiresRestart})",
              change.Path, change.Description, change.Impact, change.RequiresRestart);
          }

          // Process changes
          _currentProcessingTask = Task.Run(async () => 
          {
            try 
            {
              await ProcessConfigurationChangesAsync(_lastConfiguration, newOptions, changeResult);
            }
            catch (Exception ex)
            {
              _logger.LogError(ex, "Error in ProcessConfigurationChangesAsync");
            }
          });

          _lastConfiguration = newOptions;
        }
        catch (Exception ex)
        {
          _logger.LogError(ex, "Failed to process configuration change");
        }
      }
    }

    private async Task ProcessConfigurationChangesAsync(
      AnalyticsOptions previousConfig,
      AnalyticsOptions newConfig,
      ConfigurationChangeResult changeResult)
    {
      try
      {
        // Create change event args
        var changeEventArgs = new ConfigurationChangeEventArgs
        {
          PreviousConfiguration = previousConfig,
          NewConfiguration = newConfig,
          ChangeType = DetermineOverallChangeType(changeResult.Changes),
          Timestamp = DateTime.UtcNow,
          ChangeSource = "Runtime"
        };

        // Get all change handlers from DI container
        var changeHandlers = _serviceProvider.GetServices<IConfigurationChangeHandler>();

        // Process changes concurrently
        var handleTasks = changeHandlers.Select(handler =>
          HandleSingleChangeAsync(handler, changeEventArgs)).ToArray();

        await Task.WhenAll(handleTasks);

        // Log completion
        _logger.LogInformation("Configuration change processing completed successfully");

        if (changeResult.RequiresRestart)
        {
          _logger.LogWarning("Configuration changes require application restart to take full effect");
        }
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to process configuration changes");
      }
    }

    private async Task HandleSingleChangeAsync(
      IConfigurationChangeHandler handler,
      ConfigurationChangeEventArgs changeEventArgs)
    {
      try
      {
        await handler.HandleChangeAsync(changeEventArgs);
        _logger.LogDebug("Configuration change handled by {HandlerType}", handler.GetType().Name);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Configuration change handler {HandlerType} failed", handler.GetType().Name);
      }
    }

    private static ConfigurationChangeType DetermineOverallChangeType(List<ConfigurationChange> changes)
    {
      if (!changes.Any())
        return ConfigurationChangeType.General;

      var changeTypes = changes.Select(c => c.Type).Distinct().ToList();
      
      if (changeTypes.Count == 1)
        return changeTypes.First();

      return ConfigurationChangeType.Multiple;
    }

    /// <summary>
    /// Wait for current configuration processing to complete. Used primarily for testing.
    /// </summary>
    public async Task WaitForProcessingCompletionAsync(TimeSpan timeout = default)
    {
      var timeoutValue = timeout == default ? TimeSpan.FromSeconds(30) : timeout;
      
      var currentTask = _currentProcessingTask;
      if (currentTask != null)
      {
        try
        {
          await currentTask.WaitAsync(timeoutValue);
        }
        catch (TimeoutException)
        {
          _logger.LogWarning("Timeout waiting for configuration processing to complete");
        }
        catch (Exception ex)
        {
          _logger.LogError(ex, "Error waiting for configuration processing to complete");
        }
      }
    }

    public void Dispose()
    {
      _changeSubscription?.Dispose();
    }
  }
}