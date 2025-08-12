namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Abstraction for time provider to enable deterministic testing
/// </summary>
public interface ITimeProvider
{
  DateTime UtcNow { get; }
}

/// <summary>
/// Default implementation using system time
/// </summary>
public class SystemTimeProvider : ITimeProvider
{
  public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>
/// Test implementation with controllable time
/// </summary>
public class TestTimeProvider : ITimeProvider
{
  private DateTime _currentTime = DateTime.UtcNow;
  
  public DateTime UtcNow => _currentTime;
  
  public void AdvanceTime(TimeSpan amount)
  {
    _currentTime = _currentTime.Add(amount);
  }
  
  public void SetTime(DateTime time)
  {
    _currentTime = time;
  }
}