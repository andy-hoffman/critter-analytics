using System.Diagnostics;
using JasperFx.Events;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wolverine;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Wolverine.SideEffects;

namespace Critter.Analytics.Wolverine.Interceptors;

/// <summary>
/// Wolverine-native analytics interceptor that uses side effects instead of Task.Run
/// This provides non-blocking event capture through Wolverine's transactional side effect system
/// </summary>
public class AnalyticsSideEffectInterceptor
{
  private readonly IEventBuffer _eventBuffer;
  private readonly IAnalyticsMetrics _metrics;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<AnalyticsSideEffectInterceptor> _logger;

  public AnalyticsSideEffectInterceptor(
    IEventBuffer eventBuffer,
    IAnalyticsMetrics metrics,
    IOptions<AnalyticsOptions> options,
    ILogger<AnalyticsSideEffectInterceptor> logger)
  {
    _eventBuffer = eventBuffer;
    _metrics = metrics;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>
  /// Creates side effects for events after they are successfully committed
  /// This replaces the Task.Run approach with proper Wolverine side effects
  /// </summary>
  public IEnumerable<object> CreateAnalyticsSideEffects(IEnumerable<IEvent> events, string streamId, Type? aggregateType = null)
  {
    if (!_options.EnableRealTimeExport)
    {
      yield break;
    }

    var sideEffects = new List<object>();
    var capturedEventCount = 0;

    foreach (var @event in events)
    {
      try
      {
        // Create side effect for event capture
        var captureEffect = new AnalyticsEventCaptureSideEffect(
          Event: @event.Data,
          StreamId: Guid.Parse(streamId),
          StreamType: aggregateType?.Name,
          Timestamp: @event.Timestamp.DateTime,
          EventSequence: @event.Sequence,
          CorrelationId: Activity.Current?.Id,
          CausationId: @event.CausationId);

        sideEffects.Add(captureEffect);
        capturedEventCount++;
      }
      catch (Exception ex)
      {
        // Log but don't throw - we must not break event processing
        _logger.LogWarning(ex, "Failed to create analytics side effect for event {EventType}", 
          @event.EventType?.Name);
        
        _metrics.IncrementCounter("analytics.side_effect.creation_error", new Dictionary<string, object>
        {
          ["event_type"] = @event.EventType?.Name ?? "unknown",
          ["error_type"] = ex.GetType().Name
        });
      }
    }

    // Check if we should trigger batch processing
    if (_eventBuffer.ShouldTriggerFlush())
    {
      var bufferCount = _eventBuffer.Count;
      var timeSinceLastFlush = DateTime.UtcNow - DateTime.UtcNow; // This would be tracked properly in real implementation
      
      var batchTrigger = new AnalyticsBatchTriggerSideEffect(
        BufferCount: bufferCount,
        TimeSinceLastFlush: timeSinceLastFlush,
        BatchThreshold: _options.RealTimeExport.BatchSize,
        FlushInterval: _options.RealTimeExport.FlushInterval);

      sideEffects.Add(batchTrigger);
      
      // Mark that we triggered a flush
      _eventBuffer.MarkFlushTriggered();
      
      _logger.LogDebug("Added batch trigger side effect for {EventCount} events", capturedEventCount);
    }

    _logger.LogDebug("Created {SideEffectCount} analytics side effects for {EventCount} events", 
      sideEffects.Count, capturedEventCount);

    foreach (var sideEffect in sideEffects)
    {
      yield return sideEffect;
    }
  }
}

/// <summary>
/// Middleware that can be applied to Wolverine command handlers to automatically generate analytics side effects
/// </summary>
public class AnalyticsMiddleware
{
  private readonly AnalyticsSideEffectInterceptor _interceptor;
  private readonly ILogger<AnalyticsMiddleware> _logger;

  public AnalyticsMiddleware(
    AnalyticsSideEffectInterceptor interceptor,
    ILogger<AnalyticsMiddleware> logger)
  {
    _interceptor = interceptor;
    _logger = logger;
  }

  /// <summary>
  /// Middleware method that wraps command handlers to add analytics side effects
  /// </summary>
  public async Task<(TResult, object[])> ExecuteAsync<TCommand, TResult>(
    TCommand command,
    Func<TCommand, Task<TResult>> handler,
    IMessageContext context)
    where TResult : class
  {
    // Execute the original handler
    var result = await handler(command);

    // Extract events from the result if it contains them
    var sideEffects = new List<object>();
    
    try
    {
      // Check if result contains events (common pattern in event sourcing)
      if (result is IEnumerable<IEvent> events)
      {
        var streamId = ExtractStreamId(command, context);
        var aggregateType = ExtractAggregateType(command);
        
        var analyticsSideEffects = _interceptor.CreateAnalyticsSideEffects(events, streamId, aggregateType);
        sideEffects.AddRange(analyticsSideEffects);
      }
      // Check if result is a tuple with events
      else if (IsEventTuple(result, out var extractedEvents, out var extractedStreamId, out var extractedAggregateType))
      {
        var analyticsSideEffects = _interceptor.CreateAnalyticsSideEffects(
          extractedEvents, 
          extractedStreamId, 
          extractedAggregateType);
        sideEffects.AddRange(analyticsSideEffects);
      }
    }
    catch (Exception ex)
    {
      // Log but don't throw - analytics should not break the main flow
      _logger.LogError(ex, "Failed to create analytics side effects for command {CommandType}", typeof(TCommand).Name);
    }

    return (result, sideEffects.ToArray());
  }

  private static string ExtractStreamId<TCommand>(TCommand command, IMessageContext context)
  {
    // Try to extract stream ID from command properties
    var commandType = typeof(TCommand);
    
    // Look for common ID properties
    var idProperty = commandType.GetProperty("Id") ?? 
                    commandType.GetProperty("StreamId") ?? 
                    commandType.GetProperty("AggregateId");
    
    if (idProperty != null && idProperty.GetValue(command) is Guid guidId)
    {
      return guidId.ToString();
    }

    // Fallback to correlation ID or generate new
    return context.CorrelationId ?? Guid.NewGuid().ToString();
  }

  private static Type? ExtractAggregateType<TCommand>(TCommand command)
  {
    var commandType = typeof(TCommand);
    var commandName = commandType.Name;
    
    // Try to infer aggregate type from command name
    // E.g., CreateOrderCommand -> Order
    if (commandName.EndsWith("Command"))
    {
      var baseName = commandName[..^7]; // Remove "Command"
      if (baseName.StartsWith("Create") || baseName.StartsWith("Update") || baseName.StartsWith("Delete"))
      {
        // Extract the entity name (e.g., CreateOrder -> Order)
        var words = System.Text.RegularExpressions.Regex.Split(baseName, @"(?<!^)(?=[A-Z])");
        if (words.Length > 1)
        {
          return Type.GetType($"{commandType.Namespace?.Replace(".Commands", ".Aggregates")}.{words[1]}");
        }
      }
    }

    return null; // Could not infer aggregate type
  }

  private static bool IsEventTuple(object result, out IEnumerable<IEvent> events, out string streamId, out Type? aggregateType)
  {
    events = Enumerable.Empty<IEvent>();
    streamId = Guid.NewGuid().ToString();
    aggregateType = null;

    // Check for common tuple patterns like (Event, SideEffect) or (List<Event>, StreamId)
    var resultType = result.GetType();
    
    if (resultType.IsGenericType && resultType.GetGenericTypeDefinition().Name.StartsWith("ValueTuple"))
    {
      var fields = resultType.GetFields();
      
      // Look for IEvent or IEnumerable<IEvent> in the tuple
      foreach (var field in fields)
      {
        var fieldValue = field.GetValue(result);
        
        if (fieldValue is IEvent singleEvent)
        {
          events = new[] { singleEvent };
          return true;
        }
        else if (fieldValue is IEnumerable<IEvent> eventCollection)
        {
          events = eventCollection;
          return true;
        }
      }
    }

    return false;
  }
}

/// <summary>
/// Extension methods for easy registration of analytics middleware
/// </summary>
public static class AnalyticsMiddlewareExtensions
{
  /// <summary>
  /// Configures Wolverine to use analytics middleware for specified command types
  /// </summary>
  public static WolverineOptions UseAnalyticsMiddleware(this WolverineOptions opts, params Type[] commandTypes)
  {
    var commandTypeSet = new HashSet<Type>(commandTypes);
    opts.Policies.AddMiddleware(typeof(AnalyticsMiddleware), chain => 
      commandTypeSet.Contains(chain.MessageType));

    return opts;
  }

  /// <summary>
  /// Configures Wolverine to use analytics middleware for all command types in specified assemblies
  /// </summary>
  public static WolverineOptions UseAnalyticsMiddleware(this WolverineOptions opts, params System.Reflection.Assembly[] assemblies)
  {
    var commandTypes = assemblies.SelectMany(assembly =>
      assembly.GetTypes()
        .Where(t => t.Name.EndsWith("Command") && !t.IsAbstract && !t.IsInterface))
      .ToHashSet();

    opts.Policies.AddMiddleware(typeof(AnalyticsMiddleware), chain =>
      commandTypes.Contains(chain.MessageType));

    return opts;
  }
}