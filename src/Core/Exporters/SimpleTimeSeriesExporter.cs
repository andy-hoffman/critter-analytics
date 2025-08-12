using System.Diagnostics;
using System.Reflection;
using Marten;
using Marten.Linq;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Time series data exporter that queries Marten projections and exports to analytical formats
/// </summary>
public class SimpleTimeSeriesExporter : ITimeSeriesExporter
{
  private readonly IDocumentStore _documentStore;
  private readonly TypeDiscoveryService _typeDiscovery;
  private readonly IParquetWriter _parquetWriter;
  private readonly IStorageProvider _storageProvider;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<SimpleTimeSeriesExporter> _logger;
  private readonly MethodInfo _exportMetricsInternalMethod;

  public SimpleTimeSeriesExporter(
    IDocumentStore documentStore,
    TypeDiscoveryService typeDiscovery,
    IParquetWriter parquetWriter,
    IStorageProvider storageProvider,
    AnalyticsOptions options,
    ILogger<SimpleTimeSeriesExporter> logger)
  {
    _documentStore = documentStore ?? throw new ArgumentNullException(nameof(documentStore));
    _typeDiscovery = typeDiscovery ?? throw new ArgumentNullException(nameof(typeDiscovery));
    _parquetWriter = parquetWriter ?? throw new ArgumentNullException(nameof(parquetWriter));
    _storageProvider = storageProvider ?? throw new ArgumentNullException(nameof(storageProvider));
    _options = options ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    // Cache reflection for generic method invocation
    _exportMetricsInternalMethod = GetType()
      .GetMethod(nameof(ExportMetricsInternal), BindingFlags.NonPublic | BindingFlags.Instance)!;
  }

  public async Task<ComponentExportResult> ExportMetrics<T>(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default) where T : class
  {
    var stopwatch = Stopwatch.StartNew();
    var typeName = typeof(T).Name;
    
    _logger.LogInformation("Starting time series export for type {Type} from {From} to {To}", 
      typeName, from, to);

    try
    {
      return await ExportMetricsInternal<T>(from, to, cancellationToken);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to export time series metrics for type {Type}", typeName);
      return ComponentExportResult.CreateFailure($"TimeSeries-{typeName}", stopwatch.Elapsed, ex.Message, ex);
    }
    finally
    {
      stopwatch.Stop();
      _logger.LogInformation("Completed time series export for type {Type} in {Duration}ms", 
        typeName, stopwatch.ElapsedMilliseconds);
    }
  }

  public async Task<IReadOnlyList<ComponentExportResult>> ExportMultipleMetrics(
    IEnumerable<Type> metricsTypes, 
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken = default)
  {
    var types = metricsTypes.ToList();
    _logger.LogInformation("Starting batch time series export for {Count} types from {From} to {To}", 
      types.Count, from, to);

    var tasks = types.Select(async type =>
    {
      try
      {
        // Use reflection to call the generic method
        var result = await (Task<ComponentExportResult>)_exportMetricsInternalMethod
          .MakeGenericMethod(type)
          .Invoke(this, new object[] { from, to, cancellationToken })!;
        
        return result;
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to export time series metrics for type {Type}", type.Name);
        return ComponentExportResult.CreateFailure($"TimeSeries-{type.Name}", TimeSpan.Zero, ex.Message, ex);
      }
    });

    var results = await Task.WhenAll(tasks);
    
    _logger.LogInformation("Completed batch time series export for {Count} types. Success: {SuccessCount}, Failed: {FailureCount}", 
      types.Count, results.Count(r => r.Success), results.Count(r => !r.Success));
    
    return results;
  }

  public async Task<IReadOnlyList<ComponentExportResult>> ExportLatestMetrics(
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Starting export of latest time series metrics");

    // Discover time series types from configuration
    var timeSeriesTypes = _typeDiscovery.DiscoverTimeSeriesProjections();
    
    if (!timeSeriesTypes.Any())
    {
      _logger.LogWarning("No time series projection types found for export");
      return new List<ComponentExportResult>();
    }

    // Export latest data (last 24 hours by default)
    var to = DateTimeOffset.UtcNow;
    var from = to.AddDays(-1);

    return await ExportMultipleMetrics(timeSeriesTypes, from, to, cancellationToken);
  }

  private async Task<ComponentExportResult> ExportMetricsInternal<T>(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken) where T : class
  {
    var stopwatch = Stopwatch.StartNew();
    var typeName = typeof(T).Name;

    try
    {
      var metrics = await QueryTimeSeriesData<T>(from, to, cancellationToken);
      
      if (!metrics.Any())
      {
        _logger.LogInformation("No time series data found for type {Type} in date range", typeName);
        return ComponentExportResult.CreateSuccess($"TimeSeries-{typeName}", 0, stopwatch.Elapsed);
      }

      // Generate partition info
      var partitionInfo = new PartitionInfo
      {
        EventType = typeName,
        Timestamp = from,
        CustomPartitions = new Dictionary<string, string>
        {
          ["year"] = from.Year.ToString("D4"),
          ["month"] = from.Month.ToString("D2")
        },
        FilePrefix = $"{typeName}_{from:yyyy-MM-dd}_to_{to:yyyy-MM-dd}"
      };
      
      // Write to Parquet format
      var storagePath = await _parquetWriter.WriteAsync(metrics, partitionInfo, cancellationToken);
      
      _logger.LogInformation("Successfully exported {Count} time series records for type {Type} to {Path}", 
        metrics.Count, typeName, storagePath);

      return ComponentExportResult.CreateSuccess($"TimeSeries-{typeName}", metrics.Count, stopwatch.Elapsed);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to export time series metrics for type {Type}", typeName);
      return ComponentExportResult.CreateFailure($"TimeSeries-{typeName}", stopwatch.Elapsed, ex.Message, ex);
    }
  }

  private async Task<List<T>> QueryTimeSeriesData<T>(
    DateTimeOffset from, 
    DateTimeOffset to, 
    CancellationToken cancellationToken) where T : class
  {
    await using var session = _documentStore.QuerySession();
    
    // Try to query based on common time series patterns
    var query = session.Query<T>();
    
    // Look for common timestamp properties to filter by
    var timeProperty = GetTimeProperty<T>();
    if (timeProperty != null)
    {
      // Apply date range filtering if we found a time property
      query = ApplyDateFilter(query, timeProperty, from, to) as IMartenQueryable<T> ?? query;
    }

    // Apply batching to avoid memory issues
    var batchSize = _options.Performance?.QueryBatchSize ?? 10000;
    var results = new List<T>();
    var offset = 0;

    while (!cancellationToken.IsCancellationRequested)
    {
      var batch = await query
        .Skip(offset)
        .Take(batchSize)
        .ToListAsync(cancellationToken);

      if (!batch.Any())
        break;

      results.AddRange(batch);
      offset += batchSize;

      // Yield control periodically
      await Task.Yield();
    }

    return results;
  }

  private static PropertyInfo? GetTimeProperty<T>()
  {
    var type = typeof(T);
    
    // Common timestamp property names in time series data
    var timePropertyNames = new[] 
    { 
      "Date", "Timestamp", "CreatedAt", "UpdatedAt", "LastUpdated", "LastModified", "Time" 
    };
    
    return timePropertyNames
      .Select(name => type.GetProperty(name))
      .FirstOrDefault(prop => prop != null && IsDateTimeProperty(prop));
  }

  private static bool IsDateTimeProperty(PropertyInfo property)
  {
    var propertyType = property.PropertyType;
    return propertyType == typeof(DateTime) || 
           propertyType == typeof(DateTime?) ||
           propertyType == typeof(DateTimeOffset) || 
           propertyType == typeof(DateTimeOffset?);
  }

  private static IQueryable<T> ApplyDateFilter<T>(
    IQueryable<T> query, 
    PropertyInfo timeProperty, 
    DateTimeOffset from, 
    DateTimeOffset to) where T : class
  {
    // Build a dynamic LINQ expression for date filtering
    var parameter = System.Linq.Expressions.Expression.Parameter(typeof(T), "x");
    var property = System.Linq.Expressions.Expression.Property(parameter, timeProperty);
    
    System.Linq.Expressions.Expression comparison;
    
    if (timeProperty.PropertyType == typeof(DateTime) || timeProperty.PropertyType == typeof(DateTime?))
    {
      var fromValue = System.Linq.Expressions.Expression.Constant(from.DateTime);
      var toValue = System.Linq.Expressions.Expression.Constant(to.DateTime);
      
      var greaterThan = System.Linq.Expressions.Expression.GreaterThanOrEqual(property, fromValue);
      var lessThan = System.Linq.Expressions.Expression.LessThan(property, toValue);
      comparison = System.Linq.Expressions.Expression.AndAlso(greaterThan, lessThan);
    }
    else
    {
      var fromValue = System.Linq.Expressions.Expression.Constant(from);
      var toValue = System.Linq.Expressions.Expression.Constant(to);
      
      var greaterThan = System.Linq.Expressions.Expression.GreaterThanOrEqual(property, fromValue);
      var lessThan = System.Linq.Expressions.Expression.LessThan(property, toValue);
      comparison = System.Linq.Expressions.Expression.AndAlso(greaterThan, lessThan);
    }
    
    var lambda = System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(comparison, parameter);
    
    return query.Where(lambda);
  }

}