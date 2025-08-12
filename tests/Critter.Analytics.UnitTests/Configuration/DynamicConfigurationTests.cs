using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using FluentValidation;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Configuration.Dynamic;
using Critter.Analytics.Core.Configuration.Validation;
using Critter.Analytics.Core.Models;
using Xunit;

namespace Critter.Analytics.UnitTests.Configuration
{
  /// <summary>
  /// Tests for dynamic configuration change detection and handling
  /// </summary>
  public class DynamicConfigurationTests
  {
    [Fact]
    public void ConfigurationChangeDetector_DetectsStorageChanges()
    {
      // Arrange
      var detector = new ConfigurationChangeDetector(NullLogger<ConfigurationChangeDetector>.Instance);
      
      var previous = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.Local, LocalPath = "./old-path" }
      };
      
      var current = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.S3, BucketName = "new-bucket", Region = "us-west-2" }
      };

      // Act
      var result = detector.DetectChanges(previous, current);

      // Assert
      Assert.True(result.HasChanges);
      Assert.True(result.RequiresRestart);
      Assert.Equal(ConfigurationChangeImpact.High, result.HighestImpact);
      
      var storageProviderChange = result.Changes.FirstOrDefault(c => c.Path == "Storage.Provider");
      Assert.NotNull(storageProviderChange);
      Assert.Equal(StorageProvider.Local, storageProviderChange.PreviousValue);
      Assert.Equal(StorageProvider.S3, storageProviderChange.NewValue);
    }

    [Fact]
    public void ConfigurationChangeDetector_DetectsScheduleChanges()
    {
      // Arrange
      var detector = new ConfigurationChangeDetector(NullLogger<ConfigurationChangeDetector>.Instance);
      
      var previous = new AnalyticsOptions
      {
        Schedules = new List<ExportSchedule>
        {
          new() { Name = "schedule1", Type = ExportType.Incremental, Interval = TimeSpan.FromMinutes(5) }
        }
      };
      
      var current = new AnalyticsOptions
      {
        Schedules = new List<ExportSchedule>
        {
          new() { Name = "schedule1", Type = ExportType.Incremental, Interval = TimeSpan.FromMinutes(10) },
          new() { Name = "schedule2", Type = ExportType.Full, DailyAt = new TimeOnly(2, 0) }
        }
      };

      // Act
      var result = detector.DetectChanges(previous, current);

      // Assert
      Assert.True(result.HasChanges);
      
      // Should detect interval change
      var intervalChange = result.Changes.FirstOrDefault(c => c.Path == "Schedules[schedule1].Interval");
      Assert.NotNull(intervalChange);
      
      // Should detect new schedule
      var newSchedule = result.Changes.FirstOrDefault(c => c.Path == "Schedules[schedule2]");
      Assert.NotNull(newSchedule);
    }

    [Fact]
    public void ConfigurationChangeDetector_DetectsRealTimeExportChanges()
    {
      // Arrange
      var detector = new ConfigurationChangeDetector(NullLogger<ConfigurationChangeDetector>.Instance);
      
      var previous = new AnalyticsOptions
      {
        EnableRealTimeExport = true,
        RealTimeExport = new RealTimeExportOptions { BufferSize = 10000, BatchSize = 1000 }
      };
      
      var current = new AnalyticsOptions
      {
        EnableRealTimeExport = true,
        RealTimeExport = new RealTimeExportOptions { BufferSize = 50000, BatchSize = 2000 }
      };

      // Act
      var result = detector.DetectChanges(previous, current);

      // Assert
      Assert.True(result.HasChanges);
      
      var bufferSizeChange = result.Changes.FirstOrDefault(c => c.Path == "RealTimeExport.BufferSize");
      Assert.NotNull(bufferSizeChange);
      Assert.True(bufferSizeChange.RequiresRestart); // Buffer size change requires restart
      
      var batchSizeChange = result.Changes.FirstOrDefault(c => c.Path == "RealTimeExport.BatchSize");
      Assert.NotNull(batchSizeChange);
    }

    [Fact]
    public void ConfigurationChangeDetector_DetectsPerformanceChanges()
    {
      // Arrange
      var detector = new ConfigurationChangeDetector(NullLogger<ConfigurationChangeDetector>.Instance);
      
      var previous = new AnalyticsOptions
      {
        Performance = new PerformanceOptions 
        { 
          MaxParallelExports = 3,
          QueryBatchSize = 10000,
          EnableCircuitBreaker = false
        }
      };
      
      var current = new AnalyticsOptions
      {
        Performance = new PerformanceOptions 
        { 
          MaxParallelExports = 5,
          QueryBatchSize = 15000,
          EnableCircuitBreaker = true
        }
      };

      // Act
      var result = detector.DetectChanges(previous, current);

      // Assert
      Assert.True(result.HasChanges);
      Assert.Equal(ConfigurationChangeImpact.High, result.HighestImpact);
      
      var parallelExportsChange = result.Changes.FirstOrDefault(c => c.Path == "Performance.MaxParallelExports");
      Assert.NotNull(parallelExportsChange);
      
      var circuitBreakerChange = result.Changes.FirstOrDefault(c => c.Path == "Performance.EnableCircuitBreaker");
      Assert.NotNull(circuitBreakerChange);
    }

    [Fact]
    public void ConfigurationChangeDetector_NoChanges_ReturnsEmptyResult()
    {
      // Arrange
      var detector = new ConfigurationChangeDetector(NullLogger<ConfigurationChangeDetector>.Instance);
      
      var options = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.Local, LocalPath = "./test" },
        Performance = new PerformanceOptions { MaxParallelExports = 3 }
      };

      // Act
      var result = detector.DetectChanges(options, options);

      // Assert
      Assert.False(result.HasChanges);
      Assert.Empty(result.Changes);
      Assert.Equal(ConfigurationChangeImpact.None, result.HighestImpact);
      Assert.False(result.RequiresRestart);
    }

    [Fact]
    public async Task DynamicConfigurationService_HandlesValidConfigurationChange()
    {
      // Arrange
      var services = new ServiceCollection();
      services.AddLogging();
      services.AddScoped<IValidator<AnalyticsOptions>, AnalyticsOptionsValidator>();
      services.AddScoped<IValidator<StorageOptions>, StorageOptionsValidator>();
      services.AddScoped<IValidator<ExportSchedule>, ExportScheduleValidator>();
      services.AddScoped<IValidator<RealTimeExportOptions>, RealTimeExportOptionsValidator>();
      services.AddScoped<IValidator<PerformanceOptions>, PerformanceOptionsValidator>();
      
      services.AddSingleton<ConfigurationChangeDetector>();
      services.AddSingleton<TestConfigurationChangeHandler>();
      services.AddTransient<IConfigurationChangeHandler>(sp => sp.GetRequiredService<TestConfigurationChangeHandler>());

      var serviceProvider = services.BuildServiceProvider();
      
      var initialOptions = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.Local, LocalPath = "./test" },
        Performance = new PerformanceOptions { MaxParallelExports = 3 },
        EnableEventStreamExport = true,
        EnableRealTimeExport = true // Enable real-time export to avoid validation error
      };

      var optionsMonitor = new TestOptionsMonitor<AnalyticsOptions>(initialOptions);
      var validator = serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();
      var changeDetector = serviceProvider.GetRequiredService<ConfigurationChangeDetector>();
      
      var service = new DynamicConfigurationService(
        optionsMonitor,
        serviceProvider,
        validator,
        changeDetector,
        NullLogger<DynamicConfigurationService>.Instance);

      var changeHandler = serviceProvider.GetRequiredService<TestConfigurationChangeHandler>();

      // Act
      await service.StartAsync(CancellationToken.None);
      
      // First, test the change detector directly to ensure it works
      var newOptions = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.Local, LocalPath = "./test" },
        Performance = new PerformanceOptions { MaxParallelExports = 5 }, // Changed
        EnableEventStreamExport = true,
        EnableRealTimeExport = true
      };
      
      var directChangeResult = changeDetector.DetectChanges(initialOptions, newOptions);
      Assert.True(directChangeResult.HasChanges, "Direct change detection should find changes");
      Assert.Contains(directChangeResult.Changes, c => c.Path == "Performance.MaxParallelExports");
      
      // Now trigger the actual change
      optionsMonitor.TriggerChange(newOptions);
      
      // Wait for processing to complete
      await service.WaitForProcessingCompletionAsync(TimeSpan.FromSeconds(5));

      // Assert
      Assert.True(changeHandler.HandleChangeCalled);
      Assert.NotNull(changeHandler.LastChangeArgs);

      await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task DynamicConfigurationService_RejectsInvalidConfiguration()
    {
      // Arrange
      var services = new ServiceCollection();
      services.AddLogging();
      services.AddScoped<IValidator<AnalyticsOptions>, AnalyticsOptionsValidator>();
      services.AddScoped<IValidator<StorageOptions>, StorageOptionsValidator>();
      services.AddScoped<IValidator<ExportSchedule>, ExportScheduleValidator>();
      services.AddScoped<IValidator<RealTimeExportOptions>, RealTimeExportOptionsValidator>();
      services.AddScoped<IValidator<PerformanceOptions>, PerformanceOptionsValidator>();
      
      services.AddSingleton<ConfigurationChangeDetector>();
      services.AddSingleton<TestConfigurationChangeHandler>();
      services.AddTransient<IConfigurationChangeHandler>(sp => sp.GetRequiredService<TestConfigurationChangeHandler>());

      var serviceProvider = services.BuildServiceProvider();
      
      var initialOptions = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.Local, LocalPath = "./test" },
        Performance = new PerformanceOptions { MaxParallelExports = 3 },
        EnableEventStreamExport = true
      };

      var optionsMonitor = new TestOptionsMonitor<AnalyticsOptions>(initialOptions);
      var validator = serviceProvider.GetRequiredService<IValidator<AnalyticsOptions>>();
      var changeDetector = serviceProvider.GetRequiredService<ConfigurationChangeDetector>();
      
      var service = new DynamicConfigurationService(
        optionsMonitor,
        serviceProvider,
        validator,
        changeDetector,
        NullLogger<DynamicConfigurationService>.Instance);

      var changeHandler = serviceProvider.GetRequiredService<TestConfigurationChangeHandler>();

      // Act
      await service.StartAsync(CancellationToken.None);
      
      // Trigger invalid configuration change
      var invalidOptions = new AnalyticsOptions
      {
        Storage = new StorageOptions { Provider = StorageProvider.Local, LocalPath = "./test" },
        Performance = new PerformanceOptions { MaxParallelExports = 0 }, // Invalid
        EnableEventStreamExport = false,
        EnableAggregateExport = false,
        EnableTimeSeriesExport = false // No export types enabled - invalid
      };
      
      optionsMonitor.TriggerChange(invalidOptions);
      
      // Wait for processing to complete
      await service.WaitForProcessingCompletionAsync(TimeSpan.FromSeconds(5));

      // Assert - change should be rejected
      Assert.False(changeHandler.HandleChangeCalled);

      await service.StopAsync(CancellationToken.None);
    }

    // Test helper classes
    private class TestOptionsMonitor<T> : IOptionsMonitor<T>
    {
      private T _currentValue;
      private readonly List<Action<T, string?>> _listeners = new();

      public TestOptionsMonitor(T initialValue)
      {
        _currentValue = initialValue;
      }

      public T CurrentValue => _currentValue;

      public T Get(string? name) => _currentValue;

      public IDisposable OnChange(Action<T, string?> listener)
      {
        _listeners.Add(listener);
        return new TestDisposable(() => _listeners.Remove(listener));
      }

      public void TriggerChange(T newValue)
      {
        _currentValue = newValue;
        foreach (var listener in _listeners)
        {
          listener(newValue, null);
        }
      }
    }

    private class TestDisposable : IDisposable
    {
      private readonly Action _disposeAction;

      public TestDisposable(Action disposeAction)
      {
        _disposeAction = disposeAction;
      }

      public void Dispose() => _disposeAction();
    }

    private class TestConfigurationChangeHandler : IConfigurationChangeHandler
    {
      public bool HandleChangeCalled { get; private set; }
      public ConfigurationChangeEventArgs? LastChangeArgs { get; private set; }

      public Task HandleChangeAsync(ConfigurationChangeEventArgs args, CancellationToken cancellationToken = default)
      {
        HandleChangeCalled = true;
        LastChangeArgs = args;
        return Task.CompletedTask;
      }
    }
  }
}