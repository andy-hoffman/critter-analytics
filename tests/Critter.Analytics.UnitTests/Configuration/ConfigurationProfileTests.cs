using Microsoft.Extensions.Logging.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Configuration.Profiles;
using Xunit;

namespace Critter.Analytics.UnitTests.Configuration
{
  /// <summary>
  /// Tests for configuration profiles
  /// </summary>
  public class ConfigurationProfileTests
  {
    [Fact]
    public void DevelopmentProfile_ProducesValidConfiguration()
    {
      // Arrange
      var profile = new DevelopmentProfile();
      var builder = new AnalyticsOptionsBuilder();

      // Act
      profile.Configure(builder);
      var options = builder.Build();

      // Assert
      Assert.Equal(StorageProvider.Local, options.Storage.Provider);
      Assert.True(options.TestMode);
      Assert.Equal(1, options.Performance.MaxParallelExports);
      Assert.False(options.Performance.EnableCircuitBreaker);
      Assert.False(options.Performance.EnableBackpressure);
      
      // Should have at least one schedule
      Assert.NotEmpty(options.Schedules);
      
      // Real-time export should be configured with small buffers
      if (options.EnableRealTimeExport)
      {
        Assert.True(options.RealTimeExport.BufferSize <= 5000);
        Assert.Equal(1, options.RealTimeExport.MaxConcurrentWrites);
      }
    }

    [Fact]
    public void StagingProfile_ProducesValidConfiguration()
    {
      // Arrange
      Environment.SetEnvironmentVariable("ANALYTICS_S3_BUCKET", "test-staging-bucket");
      Environment.SetEnvironmentVariable("AWS_REGION", "us-east-1");
      
      var profile = new StagingProfile();
      var builder = new AnalyticsOptionsBuilder();

      // Act
      profile.Configure(builder);
      var options = builder.Build();

      // Assert
      Assert.Equal(StorageProvider.S3, options.Storage.Provider);
      Assert.False(options.TestMode);
      Assert.True(options.Performance.EnableCircuitBreaker);
      Assert.True(options.Performance.EnableBackpressure);
      Assert.True(options.Performance.MaxParallelExports <= 5); // Conservative limits
      
      // Should have moderate settings
      Assert.True(options.RealTimeExport.BufferSize >= 10000);
      Assert.True(options.RealTimeExport.MaxConcurrentWrites <= 3);
    }

    [Fact]
    public void ProductionProfile_ProducesValidConfiguration()
    {
      // Arrange
      Environment.SetEnvironmentVariable("ANALYTICS_S3_BUCKET", "test-production-bucket");
      Environment.SetEnvironmentVariable("AWS_REGION", "us-east-1");
      
      var profile = new ProductionProfile();
      var builder = new AnalyticsOptionsBuilder();

      // Act
      profile.Configure(builder);
      var options = builder.Build();

      // Assert
      Assert.Equal(StorageProvider.S3, options.Storage.Provider);
      Assert.False(options.TestMode);
      Assert.True(options.Performance.EnableCircuitBreaker);
      Assert.True(options.Performance.EnableBackpressure);
      Assert.True(options.TrackExportState);
      
      // Should have high-performance settings
      Assert.True(options.RealTimeExport.BufferSize >= 50000);
      Assert.True(options.Performance.MaxParallelExports >= Environment.ProcessorCount);
      
      // Should have multiple schedules
      Assert.True(options.Schedules.Count >= 3);
      
      // Should have event filtering for security
      Assert.NotNull(options.EventFilter);
      Assert.NotEmpty(options.EventFilter.ExcludeEventTypes);
      
      // Should have aggregate export configuration
      Assert.NotNull(options.AggregateExport);
      Assert.True(options.AggregateExport.EnableCompression);
      Assert.True(options.AggregateExport.EnableChangeTracking);
    }

    [Fact]
    public void TestingProfile_ProducesValidConfiguration()
    {
      // Arrange
      var profile = new TestingProfile();
      var builder = new AnalyticsOptionsBuilder();

      // Act
      profile.Configure(builder);
      var options = builder.Build();

      // Assert
      Assert.Equal(StorageProvider.Local, options.Storage.Provider);
      Assert.True(options.TestMode);
      Assert.Equal(1, options.Performance.MaxParallelExports); // Single-threaded
      Assert.False(options.Performance.EnableCircuitBreaker);
      Assert.False(options.Performance.EnableBackpressure);
      
      // Should have minimal settings
      Assert.True(options.RealTimeExport.BufferSize <= 1000);
      Assert.Equal(1, options.RealTimeExport.MaxConcurrentWrites);
      Assert.True(options.RealTimeExport.FlushInterval <= TimeSpan.FromSeconds(5));
      
      // Should have fast timeouts
      Assert.True(options.Performance.QueryTimeout <= TimeSpan.FromSeconds(30));
      Assert.True(options.Performance.MaxMemoryUsageBytes <= 100 * 1024 * 1024); // 100MB
    }

    [Fact]
    public void ConfigurationProfileManager_DetectsEnvironmentCorrectly()
    {
      // Arrange
      var logger = NullLogger<ConfigurationProfileManager>.Instance;
      var manager = new ConfigurationProfileManager(logger);

      // Test environment variable detection
      Environment.SetEnvironmentVariable("ANALYTICS_ENVIRONMENT", "Production");
      var profile = manager.GetProfile();
      Assert.Equal(EnvironmentType.Production, profile.Environment);

      Environment.SetEnvironmentVariable("ANALYTICS_ENVIRONMENT", "Development");
      profile = manager.GetProfile();
      Assert.Equal(EnvironmentType.Development, profile.Environment);

      // Clean up
      Environment.SetEnvironmentVariable("ANALYTICS_ENVIRONMENT", null);
    }

    [Fact]
    public void ConfigurationProfileManager_ValidatesProfileConfiguration()
    {
      // Arrange
      var logger = NullLogger<ConfigurationProfileManager>.Instance;
      var manager = new ConfigurationProfileManager(logger);

      // Act & Assert - Should not throw for valid profiles
      var devOptions = manager.ConfigureWithProfile(EnvironmentType.Development);
      Assert.NotNull(devOptions);

      var testOptions = manager.ConfigureWithProfile(EnvironmentType.Testing);
      Assert.NotNull(testOptions);
    }

    [Fact]
    public void DevelopmentProfile_FailsValidationForNonLocalStorage()
    {
      // Arrange
      var profile = new DevelopmentProfile();
      var options = new AnalyticsOptionsBuilder()
        .WithStorage(s => s.UseS3("bucket", "region"))
        .Build();

      // Act & Assert
      Assert.Throws<InvalidOperationException>(() => profile.ValidateForEnvironment(options));
    }

    [Fact]
    public void ProductionProfile_FailsValidationForLocalStorage()
    {
      // Arrange
      var profile = new ProductionProfile();
      var options = new AnalyticsOptionsBuilder()
        .WithStorage(s => s.UseLocal("./test"))
        .Build();

      // Act & Assert
      Assert.Throws<InvalidOperationException>(() => profile.ValidateForEnvironment(options));
    }

    [Fact]
    public void ProductionProfile_FailsValidationWithoutRequiredEnvironmentVariables()
    {
      // Arrange
      Environment.SetEnvironmentVariable("ANALYTICS_S3_BUCKET", null); // Remove required env var
      
      var profile = new ProductionProfile();
      var builder = new AnalyticsOptionsBuilder();

      // Act & Assert
      Assert.Throws<InvalidOperationException>(() => profile.Configure(builder));
    }

    [Theory]
    [InlineData(EnvironmentType.Development)]
    [InlineData(EnvironmentType.Staging)]
    [InlineData(EnvironmentType.Production)]
    [InlineData(EnvironmentType.Testing)]
    public void AllProfiles_ProduceValidConfigurations(EnvironmentType environmentType)
    {
      // Arrange
      if (environmentType == EnvironmentType.Staging || environmentType == EnvironmentType.Production)
      {
        Environment.SetEnvironmentVariable("ANALYTICS_S3_BUCKET", "test-bucket");
        Environment.SetEnvironmentVariable("AWS_REGION", "us-east-1");
      }

      var logger = NullLogger<ConfigurationProfileManager>.Instance;
      var manager = new ConfigurationProfileManager(logger);

      // Act
      var options = manager.ConfigureWithProfile(environmentType);

      // Assert
      Assert.NotNull(options);
      Assert.NotNull(options.Storage);
      Assert.NotNull(options.Performance);
      Assert.NotNull(options.RealTimeExport);
      Assert.NotEmpty(options.Schedules);

      // Clean up
      Environment.SetEnvironmentVariable("ANALYTICS_S3_BUCKET", null);
      Environment.SetEnvironmentVariable("AWS_REGION", null);
    }
  }
}