using System.Runtime.CompilerServices;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Mocks;

/// <summary>
/// Mock implementation of IEventStreamExporter for testing
/// </summary>
public class MockEventStreamExporter : IEventStreamExporter
{
  private readonly List<(DateTimeOffset from, DateTimeOffset to, long? fromSequence)> _exportCalls = new();
  private ComponentExportResult? _nextResult;

  public Task<ComponentExportResult> ExportFull(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
  {
    _exportCalls.Add((from, to, null));
    return Task.FromResult(_nextResult ?? ComponentExportResult.CreateSuccess("EventStreams", 100, TimeSpan.FromMinutes(1)));
  }

  public Task<ComponentExportResult> ExportIncremental(DateTimeOffset from, DateTimeOffset to, long fromSequence, CancellationToken cancellationToken = default)
  {
    _exportCalls.Add((from, to, fromSequence));
    return Task.FromResult(_nextResult ?? ComponentExportResult.CreateSuccess("EventStreams", 50, TimeSpan.FromSeconds(30), fromSequence + 50));
  }

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
  public async IAsyncEnumerable<EventRecord> StreamEventsAsync(
    DateTimeOffset from,
    DateTimeOffset to,
    [EnumeratorCancellation] CancellationToken cancellationToken = default)
  {
    _exportCalls.Add((from, to, null));
    
    // Generate some mock events
    for (int i = 0; i < 10; i++)
    {
      yield return new EventRecord
      {
        Id = Guid.NewGuid(),
        StreamId = Guid.NewGuid(),
        Version = i + 1,
        Sequence = i + 1,
        EventType = "MockEvent",
        Data = new { Value = i },
        Timestamp = from.AddMinutes(i)
      };
    }
  }
#pragma warning restore CS1998

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
  public async IAsyncEnumerable<EventRecord> StreamEventsIncrementalAsync(
    DateTimeOffset from,
    DateTimeOffset to, 
    long fromSequence,
    [EnumeratorCancellation] CancellationToken cancellationToken = default)
  {
    _exportCalls.Add((from, to, fromSequence));
    
    // Generate some mock events starting from the sequence
    for (int i = 0; i < 5; i++)
    {
      yield return new EventRecord
      {
        Id = Guid.NewGuid(),
        StreamId = Guid.NewGuid(),
        Version = i + 1,
        Sequence = fromSequence + i + 1,
        EventType = "MockEvent",
        Data = new { Value = i },
        Timestamp = from.AddMinutes(i)
      };
    }
  }
#pragma warning restore CS1998

  // Helper methods for testing
  public void SetNextResult(ComponentExportResult result) => _nextResult = result;
  public IReadOnlyList<(DateTimeOffset from, DateTimeOffset to, long? fromSequence)> GetExportCalls() => _exportCalls.AsReadOnly();
  public void ClearCalls() => _exportCalls.Clear();
}

/// <summary>
/// Mock implementation of IAggregateExporter for testing
/// </summary>
public class MockAggregateExporter : IAggregateExporter
{
  private readonly List<(Type type, DateTimeOffset? from, DateTimeOffset? to)> _exportCalls = new();
  private ComponentExportResult? _nextResult;
  private Dictionary<Type, ComponentExportResult> _typeSpecificResults = new();

  public Task<ComponentExportResult> ExportSnapshots<T>(CancellationToken cancellationToken = default) where T : class
  {
    _exportCalls.Add((typeof(T), null, null));
    
    if (_typeSpecificResults.TryGetValue(typeof(T), out var specificResult))
    {
      return Task.FromResult(specificResult);
    }
    
    return Task.FromResult(_nextResult ?? ComponentExportResult.CreateSuccess("Aggregates", 25, TimeSpan.FromSeconds(15)));
  }

  public Task<ComponentExportResult> ExportChanged<T>(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) where T : class
  {
    _exportCalls.Add((typeof(T), from, to));
    
    if (_typeSpecificResults.TryGetValue(typeof(T), out var specificResult))
    {
      return Task.FromResult(specificResult);
    }
    
    return Task.FromResult(_nextResult ?? ComponentExportResult.CreateSuccess("Aggregates", 10, TimeSpan.FromSeconds(10)));
  }

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
  public async IAsyncEnumerable<T> StreamSnapshotsAsync<T>(
    [EnumeratorCancellation] CancellationToken cancellationToken = default) 
    where T : class
  {
    _exportCalls.Add((typeof(T), null, null));
    
    // Generate some mock aggregates
    for (int i = 0; i < 5; i++)
    {
      // Create a simple mock object - we'll use dynamic since we don't know the actual type
      var mockObject = Activator.CreateInstance<T>();
      yield return mockObject;
    }
  }
#pragma warning restore CS1998

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously
  public async IAsyncEnumerable<T> StreamChangedAsync<T>(
    DateTimeOffset from,
    DateTimeOffset to,
    [EnumeratorCancellation] CancellationToken cancellationToken = default) 
    where T : class
  {
    _exportCalls.Add((typeof(T), from, to));
    
    // Generate some mock changed aggregates
    for (int i = 0; i < 3; i++)
    {
      // Create a simple mock object - we'll use dynamic since we don't know the actual type
      var mockObject = Activator.CreateInstance<T>();
      yield return mockObject;
    }
  }
#pragma warning restore CS1998

  public async Task<IReadOnlyList<ComponentExportResult>> ExportMultipleSnapshots(IEnumerable<Type> aggregateTypes, CancellationToken cancellationToken = default)
  {
    var results = new List<ComponentExportResult>();
    foreach (var type in aggregateTypes)
    {
      var method = GetType().GetMethod(nameof(ExportSnapshots))!.MakeGenericMethod(type);
      var result = await (Task<ComponentExportResult>)method.Invoke(this, new object[] { cancellationToken })!;
      results.Add(result);
    }
    return results.AsReadOnly();
  }

  public async Task<IReadOnlyList<ComponentExportResult>> ExportMultipleChanged(IEnumerable<Type> aggregateTypes, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
  {
    var results = new List<ComponentExportResult>();
    foreach (var type in aggregateTypes)
    {
      var method = GetType().GetMethod(nameof(ExportChanged))!.MakeGenericMethod(type);
      var result = await (Task<ComponentExportResult>)method.Invoke(this, new object[] { from, to, cancellationToken })!;
      results.Add(result);
    }
    return results.AsReadOnly();
  }

  // Helper methods for testing
  public void SetNextResult(ComponentExportResult result) => _nextResult = result;
  public void SetTypeSpecificResult<T>(ComponentExportResult result) => _typeSpecificResults[typeof(T)] = result;
  public IReadOnlyList<(Type type, DateTimeOffset? from, DateTimeOffset? to)> GetExportCalls() => _exportCalls.AsReadOnly();
  public void ClearCalls() => _exportCalls.Clear();
}

/// <summary>
/// Mock implementation of ITimeSeriesExporter for testing
/// </summary>
public class MockTimeSeriesExporter : ITimeSeriesExporter
{
  private readonly List<(Type type, DateTimeOffset from, DateTimeOffset to)> _exportCalls = new();
  private ComponentExportResult? _nextResult;
  private List<ComponentExportResult> _nextMultipleResults = new();

  public Task<ComponentExportResult> ExportMetrics<T>(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) where T : class
  {
    _exportCalls.Add((typeof(T), from, to));
    return Task.FromResult(_nextResult ?? ComponentExportResult.CreateSuccess("TimeSeries", 5, TimeSpan.FromSeconds(5)));
  }

  public async Task<IReadOnlyList<ComponentExportResult>> ExportMultipleMetrics(IEnumerable<Type> metricsTypes, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
  {
    if (_nextMultipleResults.Any())
    {
      return _nextMultipleResults.AsReadOnly();
    }

    var results = new List<ComponentExportResult>();
    foreach (var type in metricsTypes)
    {
      var method = GetType().GetMethod(nameof(ExportMetrics))!.MakeGenericMethod(type);
      var result = await (Task<ComponentExportResult>)method.Invoke(this, new object[] { from, to, cancellationToken })!;
      results.Add(result);
    }
    return results.AsReadOnly();
  }

  public Task<IReadOnlyList<ComponentExportResult>> ExportLatestMetrics(CancellationToken cancellationToken = default)
  {
    if (_nextMultipleResults.Any())
    {
      return Task.FromResult<IReadOnlyList<ComponentExportResult>>(_nextMultipleResults.AsReadOnly());
    }

    var result = _nextResult ?? ComponentExportResult.CreateSuccess("TimeSeries", 10, TimeSpan.FromSeconds(3));
    return Task.FromResult<IReadOnlyList<ComponentExportResult>>(new[] { result }.AsReadOnly());
  }

  // Helper methods for testing
  public void SetNextResult(ComponentExportResult result) => _nextResult = result;
  public void SetNextMultipleResults(IEnumerable<ComponentExportResult> results) => 
    _nextMultipleResults = results.ToList();
  public IReadOnlyList<(Type type, DateTimeOffset from, DateTimeOffset to)> GetExportCalls() => _exportCalls.AsReadOnly();
  public void ClearCalls() => _exportCalls.Clear();
}