namespace Critter.Analytics.Core.Configuration.Profiles
{
  /// <summary>
  /// Represents an environment-specific configuration profile
  /// </summary>
  public enum EnvironmentType
  {
    Development,
    Staging, 
    Production,
    Testing
  }

  /// <summary>
  /// Base class for environment-specific configuration profiles
  /// </summary>
  public abstract class ConfigurationProfile
  {
    public abstract EnvironmentType Environment { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    
    /// <summary>
    /// Configure analytics options for this environment
    /// </summary>
    public abstract void Configure(AnalyticsOptionsBuilder builder);
    
    /// <summary>
    /// Validate that the configuration is appropriate for this environment
    /// </summary>
    public virtual void ValidateForEnvironment(AnalyticsOptions options)
    {
      // Base implementation - can be overridden by specific profiles
    }
  }
}