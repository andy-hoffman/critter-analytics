using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Critter.Analytics.Core.Configuration.Migration;
using Critter.Analytics.Core.Configuration.Migration.Migrations;
using Xunit;

namespace Critter.Analytics.UnitTests.Configuration
{
  /// <summary>
  /// Tests for configuration migration system
  /// </summary>
  public class ConfigurationMigrationTests
  {
    [Fact]
    public void V1_1_0_Migration_AddsRealTimeExportConfiguration()
    {
      // Arrange
      var migration = new V1_1_0_Migration();
      var v1_0_config = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local",
            "LocalPath": "./exports"
          },
          "Schedules": [
            {
              "Name": "basic-schedule",
              "Type": "Incremental",
              "Interval": "00:15:00"
            }
          ],
          "SchemaVersion": "1.0.0"
        }
        """);

      // Act
      var migratedConfig = migration.Migrate(v1_0_config);

      // Assert
      Assert.True(migration.CanMigrate(v1_0_config));
      
      var root = migratedConfig.RootElement;
      Assert.True(root.TryGetProperty("EnableRealTimeExport", out var enableRealTime));
      Assert.False(enableRealTime.GetBoolean());
      
      Assert.True(root.TryGetProperty("RealTimeExport", out var realTimeConfig));
      Assert.True(realTimeConfig.TryGetProperty("BufferSize", out var bufferSize));
      Assert.Equal(10000, bufferSize.GetInt32());
      
      Assert.True(root.TryGetProperty("Performance", out var performance));
      Assert.True(performance.TryGetProperty("MaxParallelExports", out var maxParallel));
      Assert.Equal(3, maxParallel.GetInt32());
      
      Assert.True(root.TryGetProperty("SchemaVersion", out var version));
      Assert.Equal("1.1.0", version.GetString());
    }

    [Fact]
    public void V1_2_0_Migration_AddsEventFilteringAndCheckpointCompaction()
    {
      // Arrange
      var migration = new V1_2_0_Migration();
      var v1_1_config = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local",
            "LocalPath": "./exports"
          },
          "Schedules": [
            {
              "Name": "basic-schedule",
              "Type": "Incremental",
              "Interval": "00:15:00"
            }
          ],
          "EnableRealTimeExport": false,
          "RealTimeExport": {
            "BufferSize": 10000,
            "BatchSize": 1000
          },
          "Performance": {
            "MaxParallelExports": 3,
            "QueryBatchSize": 10000
          },
          "SchemaVersion": "1.1.0"
        }
        """);

      // Act
      var migratedConfig = migration.Migrate(v1_1_config);

      // Assert
      Assert.True(migration.CanMigrate(v1_1_config));
      
      var root = migratedConfig.RootElement;
      
      Assert.True(root.TryGetProperty("CheckpointCompaction", out var checkpointCompaction));
      Assert.True(checkpointCompaction.TryGetProperty("EnableCompaction", out var enableCompaction));
      Assert.True(enableCompaction.GetBoolean());
      
      Assert.True(root.TryGetProperty("EnableEventStreamExport", out var enableEventStream));
      Assert.True(enableEventStream.GetBoolean());
      
      Assert.True(root.TryGetProperty("TrackExportState", out var trackState));
      Assert.True(trackState.GetBoolean());
      
      Assert.True(root.TryGetProperty("SchemaVersion", out var version));
      Assert.Equal("1.2.0", version.GetString());
    }

    [Fact]
    public void ConfigurationMigrationService_MigratesFromV1_0_ToCurrentVersion()
    {
      // Arrange
      var migrations = new List<IConfigurationMigration>
      {
        new V1_1_0_Migration(),
        new V1_2_0_Migration()
      };
      
      var service = new ConfigurationMigrationService(
        migrations,
        NullLogger<ConfigurationMigrationService>.Instance);
      
      var v1_0_config = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local",
            "LocalPath": "./exports"
          },
          "Schedules": [
            {
              "Name": "basic-schedule",
              "Type": "Incremental",
              "Interval": "00:15:00"
            }
          ],
          "SchemaVersion": "1.0.0"
        }
        """);

      // Act
      var result = service.MigrateConfiguration(v1_0_config, new Version(1, 0, 0), new Version(1, 2, 0));

      // Assert
      Assert.True(result.Success);
      Assert.Equal(2, result.AppliedMigrations.Count);
      Assert.Contains("1.1.0", result.AppliedMigrations[0]);
      Assert.Contains("1.2.0", result.AppliedMigrations[1]);
      
      Assert.NotNull(result.MigratedConfiguration);
      var root = result.MigratedConfiguration.RootElement;
      
      // Should have all features from both migrations
      Assert.True(root.TryGetProperty("RealTimeExport", out _));
      Assert.True(root.TryGetProperty("Performance", out _));
      Assert.True(root.TryGetProperty("CheckpointCompaction", out _));
      Assert.True(root.TryGetProperty("EnableEventStreamExport", out _));
      
      Assert.True(root.TryGetProperty("SchemaVersion", out var version));
      Assert.Equal("1.2.0", version.GetString());
    }

    [Fact]
    public void ConfigurationMigrationService_HandlesNoMigrationNeeded()
    {
      // Arrange
      var migrations = new List<IConfigurationMigration>
      {
        new V1_1_0_Migration(),
        new V1_2_0_Migration()
      };
      
      var service = new ConfigurationMigrationService(
        migrations,
        NullLogger<ConfigurationMigrationService>.Instance);
      
      var currentConfig = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local",
            "LocalPath": "./exports"
          },
          "SchemaVersion": "1.2.0"
        }
        """);

      // Act
      var result = service.MigrateConfiguration(currentConfig, new Version(1, 2, 0), new Version(1, 2, 0));

      // Assert
      Assert.True(result.Success);
      Assert.Empty(result.AppliedMigrations);
      Assert.Equal(currentConfig, result.MigratedConfiguration);
    }

    [Fact]
    public void ConfigurationMigrationService_IsMigrationNeeded_ReturnsCorrectResult()
    {
      // Arrange
      var migrations = new List<IConfigurationMigration>
      {
        new V1_1_0_Migration(),
        new V1_2_0_Migration()
      };
      
      var service = new ConfigurationMigrationService(
        migrations,
        NullLogger<ConfigurationMigrationService>.Instance);
      
      var oldConfig = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local"
          },
          "SchemaVersion": "1.0.0"
        }
        """);
      
      var currentConfig = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local"
          },
          "SchemaVersion": "1.2.0"
        }
        """);

      // Act & Assert
      Assert.True(service.IsMigrationNeeded(oldConfig));
      Assert.False(service.IsMigrationNeeded(currentConfig));
    }

    [Fact]
    public void ConfigurationMigrationService_MigrateToCurrentVersion_HandlesVersionExtraction()
    {
      // Arrange
      var migrations = new List<IConfigurationMigration>
      {
        new V1_1_0_Migration(),
        new V1_2_0_Migration()
      };
      
      var service = new ConfigurationMigrationService(
        migrations,
        NullLogger<ConfigurationMigrationService>.Instance);
      
      // Config without explicit version (should default to 1.0.0)
      var configWithoutVersion = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local",
            "LocalPath": "./exports"
          },
          "Schedules": []
        }
        """);

      // Act
      var result = service.MigrateToCurrentVersion(configWithoutVersion);

      // Assert
      Assert.True(result.Success);
      Assert.True(result.AppliedMigrations.Count > 0);
      Assert.Equal(new Version(1, 0, 0), result.FromVersion);
    }

    [Fact]
    public void ConfigurationMigrationService_GetAvailableMigrations_ReturnsAllMigrations()
    {
      // Arrange
      var migrations = new List<IConfigurationMigration>
      {
        new V1_1_0_Migration(),
        new V1_2_0_Migration()
      };
      
      var service = new ConfigurationMigrationService(
        migrations,
        NullLogger<ConfigurationMigrationService>.Instance);

      // Act
      var availableMigrations = service.GetAvailableMigrations();

      // Assert
      Assert.Equal(2, availableMigrations.Count);
      Assert.Contains(new Version(1, 1, 0), availableMigrations.Keys);
      Assert.Contains(new Version(1, 2, 0), availableMigrations.Keys);
    }

    [Fact]
    public void V1_1_0_Migration_CanMigrate_ValidatesCorrectly()
    {
      // Arrange
      var migration = new V1_1_0_Migration();
      
      var validConfig = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local"
          }
        }
        """);
      
      var invalidConfig = JsonDocument.Parse("""
        {
          "SomeOtherProperty": "value"
        }
        """);

      // Act & Assert
      Assert.True(migration.CanMigrate(validConfig));
      Assert.False(migration.CanMigrate(invalidConfig));
    }

    [Fact]
    public void ConfigurationMigrationService_HandlesInvalidMigration()
    {
      // Arrange
      var migrations = new List<IConfigurationMigration>
      {
        new TestFailingMigration()
      };
      
      var service = new ConfigurationMigrationService(
        migrations,
        NullLogger<ConfigurationMigrationService>.Instance);
      
      var config = JsonDocument.Parse("""
        {
          "Storage": {
            "Provider": "Local"
          }
        }
        """);

      // Act
      var result = service.MigrateConfiguration(config, new Version(1, 0, 0), new Version(1, 5, 0));

      // Assert
      Assert.False(result.Success);
      Assert.NotNull(result.Error);
    }

    // Test helper classes
    private class TestFailingMigration : IConfigurationMigration
    {
      public Version Version => new(1, 5, 0);
      public string Description => "Test migration that always fails";

      public bool CanMigrate(JsonDocument config) => false; // Always fails

      public JsonDocument Migrate(JsonDocument previousConfig)
      {
        throw new InvalidOperationException("Test migration failure");
      }
    }
  }
}