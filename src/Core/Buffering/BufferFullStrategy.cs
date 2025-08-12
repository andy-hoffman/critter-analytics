namespace Critter.Analytics.Core.Buffering
{
  /// <summary>
  /// Defines the strategy to use when the buffer is full
  /// </summary>
  public enum BufferFullStrategy
  {
    /// <summary>
    /// Drop the new item when buffer is full (default)
    /// </summary>
    Drop = 0,
    
    /// <summary>
    /// Wait for space to become available when buffer is full
    /// </summary>
    Wait = 1,
    
    /// <summary>
    /// Drop the oldest item to make room for the new item
    /// </summary>
    DropOldest = 2
  }
}