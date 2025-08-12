using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.IntegrationTests.TestHelpers;

/// <summary>
/// Test logger provider for capturing log messages during integration tests
/// </summary>
public class TestLoggerProvider : ILoggerProvider
{
  private readonly ConcurrentBag<TestLogger> _loggers = new();

  public ILogger CreateLogger(string categoryName)
  {
    var logger = new TestLogger(categoryName);
    _loggers.Add(logger);
    return logger;
  }

  public List<string> GetLogMessages()
  {
    return _loggers.SelectMany(l => l.Messages).ToList();
  }

  public List<(LogLevel level, string message)> GetDetailedLogMessages()
  {
    return _loggers.SelectMany(l => l.DetailedMessages).ToList();
  }

  public void Clear()
  {
    foreach (var logger in _loggers)
    {
      logger.Clear();
    }
  }

  public void Dispose()
  {
    // Nothing to dispose
  }

  private class TestLogger : ILogger
  {
    private readonly string _categoryName;
    private readonly ConcurrentBag<string> _messages = new();
    private readonly ConcurrentBag<(LogLevel level, string message)> _detailedMessages = new();

    public TestLogger(string categoryName)
    {
      _categoryName = categoryName;
    }

    public IReadOnlyList<string> Messages => _messages.ToList();
    public IReadOnlyList<(LogLevel level, string message)> DetailedMessages => _detailedMessages.ToList();

    public void Clear()
    {
      _messages.Clear();
      _detailedMessages.Clear();
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
      return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
      return true; // Capture all log levels in tests
    }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
      if (formatter != null)
      {
        var message = formatter(state, exception);
        _messages.Add(message);
        _detailedMessages.Add((logLevel, message));
      }
    }
  }
}