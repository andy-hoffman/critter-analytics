using System.Text.Json;

namespace Critter.Analytics.Core.Configuration.Migration
{
  /// <summary>
  /// Interface for configuration migrations
  /// </summary>
  public interface IConfigurationMigration
  {
    /// <summary>
    /// Version this migration applies to
    /// </summary>
    Version Version { get; }
    
    /// <summary>
    /// Description of what this migration does
    /// </summary>
    string Description { get; }
    
    /// <summary>
    /// Migrate configuration from previous version
    /// </summary>
    JsonDocument Migrate(JsonDocument previousConfig);
    
    /// <summary>
    /// Validate that migration can be applied
    /// </summary>
    bool CanMigrate(JsonDocument config);
  }

  /// <summary>
  /// Configuration migration context
  /// </summary>
  public class ConfigurationMigrationContext
  {
    public Version FromVersion { get; init; } = null!;
    public Version ToVersion { get; init; } = null!;
    public JsonDocument OriginalConfiguration { get; init; } = null!;
    public Dictionary<string, object> Metadata { get; init; } = new();
    public DateTime MigrationTimestamp { get; init; } = DateTime.UtcNow;
  }

  /// <summary>
  /// Result of a configuration migration
  /// </summary>
  public class ConfigurationMigrationResult
  {
    public bool Success { get; init; }
    public Version FromVersion { get; init; } = null!;
    public Version ToVersion { get; init; } = null!;
    public JsonDocument? MigratedConfiguration { get; init; }
    public List<string> AppliedMigrations { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public Exception? Error { get; init; }
    public DateTime MigrationTimestamp { get; init; } = DateTime.UtcNow;
  }
}