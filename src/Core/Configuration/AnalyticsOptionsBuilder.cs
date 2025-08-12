using System;
using System.Collections.Generic;

namespace Critter.Analytics.Core.Configuration
{
  public class AnalyticsOptionsBuilder
  {
    private readonly AnalyticsOptions _options = new();
    
    public AnalyticsOptionsBuilder WithStorage(Action<StorageOptionsBuilder> configure)
    {
      var builder = new StorageOptionsBuilder();
      configure(builder);
      _options.Storage = builder.Build();
      return this;
    }
    
    public AnalyticsOptionsBuilder AddSchedule(string name, Action<ScheduleBuilder> configure)
    {
      if (string.IsNullOrWhiteSpace(name))
        throw new ArgumentException("Schedule name cannot be null or empty", nameof(name));
      
      var builder = new ScheduleBuilder(name);
      configure(builder);
      _options.Schedules.Add(builder.Build());
      return this;
    }
    
    public AnalyticsOptionsBuilder IncludeAggregates<T>() where T : class
    {
      _options.AggregateTypes.Add(typeof(T));
      return this;
    }
    
    public AnalyticsOptionsBuilder IncludeAggregates<T1, T2>()
      where T1 : class
      where T2 : class
    {
      _options.AggregateTypes.AddRange(new[] { typeof(T1), typeof(T2) });
      return this;
    }
    
    public AnalyticsOptionsBuilder IncludeAggregates<T1, T2, T3>()
      where T1 : class
      where T2 : class
      where T3 : class
    {
      _options.AggregateTypes.AddRange(new[] { typeof(T1), typeof(T2), typeof(T3) });
      return this;
    }
    
    public AnalyticsOptionsBuilder IncludeAggregates(params Type[] types)
    {
      if (types == null)
        throw new ArgumentNullException(nameof(types));
      
      foreach (var type in types)
      {
        if (type == null)
          throw new ArgumentException("Aggregate type cannot be null", nameof(types));
        
        if (!type.IsClass)
          throw new ArgumentException($"Type {type.Name} must be a class", nameof(types));
        
        _options.AggregateTypes.Add(type);
      }
      
      return this;
    }
    
    public AnalyticsOptionsBuilder AddTimeSeriesProjection<T>() where T : class
    {
      _options.TimeSeriesProjections.Add(typeof(T));
      return this;
    }
    
    public AnalyticsOptionsBuilder AddTimeSeriesProjection(Type projectionType)
    {
      if (projectionType == null)
        throw new ArgumentNullException(nameof(projectionType));
      
      if (!projectionType.IsClass)
        throw new ArgumentException($"Type {projectionType.Name} must be a class", nameof(projectionType));
      
      _options.TimeSeriesProjections.Add(projectionType);
      return this;
    }
    
    public AnalyticsOptionsBuilder EnableRealTimeExport(Action<RealTimeExportOptions>? configure = null)
    {
      _options.EnableRealTimeExport = true;
      configure?.Invoke(_options.RealTimeExport);
      return this;
    }
    
    public AnalyticsOptionsBuilder DisableAutoDiscoverTypes()
    {
      _options.AutoDiscoverTypes = false;
      return this;
    }
    
    public AnalyticsOptionsBuilder WithPerformance(Action<PerformanceOptionsBuilder> configure)
    {
      var builder = new PerformanceOptionsBuilder();
      configure(builder);
      _options.Performance = builder.Build();
      return this;
    }
    
    public AnalyticsOptionsBuilder ConfigureAdvanced(Action<AnalyticsOptions> configure)
    {
      configure(_options);
      return this;
    }
    
    public AnalyticsOptionsBuilder WithEventFilter(Action<EventFilterConfiguration> configure)
    {
      _options.EventFilter ??= new EventFilterConfiguration();
      configure(_options.EventFilter);
      return this;
    }
    
    public AnalyticsOptionsBuilder WithAggregateExport(Action<AggregateExportOptions> configure)
    {
      _options.AggregateExport ??= new AggregateExportOptions();
      configure(_options.AggregateExport);
      return this;
    }

    public AnalyticsOptions Build()
    {
      _options.Validate();
      return _options;
    }
  }
  
  public class PerformanceOptionsBuilder
  {
    private readonly PerformanceOptions _options = new();
    
    public PerformanceOptionsBuilder WithMaxParallelExports(int maxParallelExports)
    {
      if (maxParallelExports <= 0)
        throw new ArgumentOutOfRangeException(nameof(maxParallelExports), "MaxParallelExports must be positive");
      
      _options.MaxParallelExports = maxParallelExports;
      return this;
    }
    
    public PerformanceOptionsBuilder WithQueryBatchSize(int queryBatchSize)
    {
      if (queryBatchSize <= 0)
        throw new ArgumentOutOfRangeException(nameof(queryBatchSize), "QueryBatchSize must be positive");
      
      _options.QueryBatchSize = queryBatchSize;
      return this;
    }
    
    public PerformanceOptionsBuilder EnableCircuitBreaker(Action<CircuitBreakerOptions>? configure = null)
    {
      _options.EnableCircuitBreaker = true;
      configure?.Invoke(_options.CircuitBreaker);
      return this;
    }
    
    public PerformanceOptionsBuilder DisableCircuitBreaker()
    {
      _options.EnableCircuitBreaker = false;
      return this;
    }
    
    public PerformanceOptionsBuilder EnableBackpressure(Action<BackpressureOptions>? configure = null)
    {
      _options.EnableBackpressure = true;
      configure?.Invoke(_options.Backpressure);
      return this;
    }
    
    public PerformanceOptionsBuilder DisableBackpressure()
    {
      _options.EnableBackpressure = false;
      return this;
    }
    
    public PerformanceOptionsBuilder ConfigureAdvanced(Action<PerformanceOptions> configure)
    {
      configure(_options);
      return this;
    }
    
    public PerformanceOptions Build()
    {
      _options.Validate();
      return _options;
    }
  }
}