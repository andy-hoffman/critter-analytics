namespace Critter.Analytics.Core.Configuration.Dynamic
{
  /// <summary>
  /// Interface for handling configuration changes at runtime
  /// </summary>
  public interface IConfigurationChangeHandler
  {
    /// <summary>
    /// Handle a configuration change event
    /// </summary>
    Task HandleChangeAsync(ConfigurationChangeEventArgs args, CancellationToken cancellationToken = default);
  }

  /// <summary>
  /// Configuration change event arguments
  /// </summary>
  public class ConfigurationChangeEventArgs
  {
    public AnalyticsOptions PreviousConfiguration { get; init; } = null!;
    public AnalyticsOptions NewConfiguration { get; init; } = null!;
    public ConfigurationChangeType ChangeType { get; init; }
    public string? ChangePath { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public string ChangeSource { get; init; } = "Unknown";
  }

  /// <summary>
  /// Types of configuration changes
  /// </summary>
  public enum ConfigurationChangeType
  {
    /// <summary>
    /// Storage configuration changed
    /// </summary>
    Storage,
    
    /// <summary>
    /// Schedule configuration changed
    /// </summary>
    Schedule,
    
    /// <summary>
    /// Real-time export configuration changed
    /// </summary>
    RealTimeExport,
    
    /// <summary>
    /// Performance configuration changed
    /// </summary>
    Performance,
    
    /// <summary>
    /// Event filter configuration changed
    /// </summary>
    EventFilter,
    
    /// <summary>
    /// Aggregate export configuration changed
    /// </summary>
    AggregateExport,
    
    /// <summary>
    /// Multiple sections changed
    /// </summary>
    Multiple,
    
    /// <summary>
    /// Unknown or general configuration change
    /// </summary>
    General
  }
}