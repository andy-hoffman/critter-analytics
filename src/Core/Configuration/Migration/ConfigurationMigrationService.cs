using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Configuration.Migration
{
  /// <summary>
  /// Service for managing configuration migrations across versions
  /// </summary>
  public class ConfigurationMigrationService
  {
    private readonly ILogger<ConfigurationMigrationService> _logger;
    private readonly Dictionary<Version, IConfigurationMigration> _migrations;
    private readonly Version _currentVersion;

    public ConfigurationMigrationService(
      IEnumerable<IConfigurationMigration> migrations,
      ILogger<ConfigurationMigrationService> logger)
    {
      _logger = logger;
      _migrations = migrations.ToDictionary(m => m.Version, m => m);
      _currentVersion = GetCurrentLibraryVersion();
      
      _logger.LogInformation("Configuration migration service initialized with {MigrationCount} migrations for version {CurrentVersion}",
        _migrations.Count, _currentVersion);
    }

    /// <summary>
    /// Migrate configuration to the current version
    /// </summary>
    public ConfigurationMigrationResult MigrateToCurrentVersion(
      JsonDocument configuration,
      Version? fromVersion = null)
    {
      try
      {
        var configVersion = fromVersion ?? ExtractConfigurationVersion(configuration);
        
        if (configVersion >= _currentVersion)
        {
          _logger.LogDebug("Configuration is already at current version {Version}", configVersion);
          return new ConfigurationMigrationResult
          {
            Success = true,
            FromVersion = configVersion,
            ToVersion = _currentVersion,
            MigratedConfiguration = configuration,
            AppliedMigrations = new List<string>(),
            Warnings = new List<string>()
          };
        }

        _logger.LogInformation("Migrating configuration from version {FromVersion} to {ToVersion}",
          configVersion, _currentVersion);

        return MigrateConfiguration(configuration, configVersion, _currentVersion);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Configuration migration failed");
        return new ConfigurationMigrationResult
        {
          Success = false,
          FromVersion = fromVersion ?? new Version(0, 0, 0),
          ToVersion = _currentVersion,
          Error = ex
        };
      }
    }

    /// <summary>
    /// Migrate configuration between specific versions
    /// </summary>
    public ConfigurationMigrationResult MigrateConfiguration(
      JsonDocument configuration,
      Version fromVersion,
      Version toVersion)
    {
      var result = new ConfigurationMigrationResult
      {
        FromVersion = fromVersion,
        ToVersion = toVersion
      };

      try
      {
        var current = configuration;
        var currentVersion = fromVersion;
        var appliedMigrations = new List<string>();
        var warnings = new List<string>();

        // Get migration path
        var migrationPath = GetMigrationPath(fromVersion, toVersion);
        if (!migrationPath.Any())
        {
          _logger.LogInformation("No migrations needed from {FromVersion} to {ToVersion}", fromVersion, toVersion);
          return new ConfigurationMigrationResult
          {
            Success = true,
            FromVersion = fromVersion,
            ToVersion = toVersion,
            MigratedConfiguration = configuration,
            AppliedMigrations = new List<string>(),
            Warnings = new List<string>()
          };
        }

        _logger.LogInformation("Applying {MigrationCount} migrations: {MigrationVersions}",
          migrationPath.Count, string.Join(" -> ", migrationPath.Select(m => m.Version)));

        // Apply migrations in sequence
        foreach (var migration in migrationPath)
        {
          _logger.LogDebug("Applying migration {Version}: {Description}", 
            migration.Version, migration.Description);

          if (!migration.CanMigrate(current))
          {
            var error = $"Migration {migration.Version} cannot be applied to current configuration";
            _logger.LogError(error);
            throw new InvalidOperationException(error);
          }

          var migrated = migration.Migrate(current);
          appliedMigrations.Add($"{migration.Version}: {migration.Description}");
          
          // Validate migration result
          if (!ValidateMigratedConfiguration(migrated, migration.Version))
          {
            warnings.Add($"Migration {migration.Version} produced potentially invalid configuration");
          }

          current = migrated;
          currentVersion = migration.Version;
        }

        _logger.LogInformation("Successfully migrated configuration from {FromVersion} to {ToVersion}, applied {MigrationCount} migrations",
          fromVersion, toVersion, appliedMigrations.Count);

        return new ConfigurationMigrationResult
        {
          Success = true,
          FromVersion = fromVersion,
          ToVersion = toVersion,
          MigratedConfiguration = current,
          AppliedMigrations = appliedMigrations,
          Warnings = warnings
        };
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Migration failed from {FromVersion} to {ToVersion}", fromVersion, toVersion);
        return new ConfigurationMigrationResult
        {
          Success = false,
          FromVersion = fromVersion,
          ToVersion = toVersion,
          Error = ex
        };
      }
    }

    /// <summary>
    /// Get available migrations
    /// </summary>
    public IReadOnlyDictionary<Version, IConfigurationMigration> GetAvailableMigrations()
    {
      return _migrations.AsReadOnly();
    }

    /// <summary>
    /// Check if migration is needed
    /// </summary>
    public bool IsMigrationNeeded(JsonDocument configuration, Version? fromVersion = null)
    {
      var configVersion = fromVersion ?? ExtractConfigurationVersion(configuration);
      return configVersion < _currentVersion;
    }

    private List<IConfigurationMigration> GetMigrationPath(Version fromVersion, Version toVersion)
    {
      var path = new List<IConfigurationMigration>();

      foreach (var migration in _migrations.Values.OrderBy(m => m.Version))
      {
        if (migration.Version > fromVersion && migration.Version <= toVersion)
        {
          path.Add(migration);
        }
      }

      return path;
    }

    private static Version ExtractConfigurationVersion(JsonDocument configuration)
    {
      try
      {
        if (configuration.RootElement.TryGetProperty("Version", out var versionProperty))
        {
          var versionString = versionProperty.GetString();
          if (Version.TryParse(versionString, out var version))
          {
            return version;
          }
        }

        // Check for schema version
        if (configuration.RootElement.TryGetProperty("SchemaVersion", out var schemaVersionProperty))
        {
          var schemaVersionString = schemaVersionProperty.GetString();
          if (Version.TryParse(schemaVersionString, out var schemaVersion))
          {
            return schemaVersion;
          }
        }

        // Default to version 1.0.0 if not specified
        return new Version(1, 0, 0);
      }
      catch
      {
        return new Version(1, 0, 0);
      }
    }

    private static Version GetCurrentLibraryVersion()
    {
      try
      {
        var assembly = typeof(ConfigurationMigrationService).Assembly;
        var version = assembly.GetName().Version;
        
        // If assembly version is the default (1.0.0.0) or not set, use our target version
        if (version == null || version == new Version(1, 0, 0, 0))
        {
          return new Version(1, 2, 0);
        }
        
        return version;
      }
      catch
      {
        return new Version(1, 2, 0);
      }
    }

    private bool ValidateMigratedConfiguration(JsonDocument configuration, Version version)
    {
      try
      {
        // Basic validation - ensure it's valid JSON and has required structure
        if (!configuration.RootElement.TryGetProperty("Storage", out _))
        {
          _logger.LogWarning("Migrated configuration missing Storage section after migration to version {Version}", version);
          return false;
        }

        return true;
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to validate migrated configuration for version {Version}", version);
        return false;
      }
    }
  }
}