namespace Critter.Analytics.Core.Configuration
{
  /// <summary>
  /// Property filter for event filtering configuration
  /// </summary>
  public class PropertyFilter
  {
    /// <summary>
    /// Dot-separated property path (e.g., "User.Email" or "Amount")
    /// </summary>
    public string PropertyPath { get; set; } = string.Empty;
    
    /// <summary>
    /// Comparison operator
    /// </summary>
    public PropertyFilterOperator Operator { get; set; } = PropertyFilterOperator.Equals;
    
    /// <summary>
    /// Value to compare against
    /// </summary>
    public object Value { get; set; } = string.Empty;
    
    /// <summary>
    /// Case sensitivity for string comparisons
    /// </summary>
    public bool CaseSensitive { get; set; } = false;
  }
}