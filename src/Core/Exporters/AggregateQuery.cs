using System.Linq.Expressions;
using Marten;
using Marten.Linq;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Interface for compiled query wrappers
/// </summary>
public interface ICompiledQuery<T> where T : class
{
  Expression<Func<T, bool>> Expression { get; }
  Func<T, bool> CompiledFunc { get; }
}

/// <summary>
/// Wrapper for compiled query expressions to improve performance
/// </summary>
public class CompiledQueryWrapper<T> : ICompiledQuery<T> where T : class
{
  public Expression<Func<T, bool>> Expression { get; }
  public Func<T, bool> CompiledFunc { get; }

  public CompiledQueryWrapper(Expression<Func<T, bool>> expression, Func<T, bool> compiledFunc)
  {
    Expression = expression;
    CompiledFunc = compiledFunc;
  }
}

/// <summary>
/// Provides efficient querying capabilities for aggregates from Marten document store
/// </summary>
public class AggregateQuery
{
  private readonly IDocumentStore _documentStore;
  private readonly ILogger<AggregateQuery> _logger;
  private readonly Dictionary<Type, object> _compiledQueries = new();
  private readonly int _defaultBatchSize;

  public AggregateQuery(
    IDocumentStore documentStore,
    ILogger<AggregateQuery> logger,
    int defaultBatchSize = 10000)
  {
    _documentStore = documentStore ?? throw new ArgumentNullException(nameof(documentStore));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _defaultBatchSize = defaultBatchSize;
  }

  /// <summary>
  /// Query all aggregates of a specific type with paging support
  /// </summary>
  public async Task<List<T>> QueryAllAsync<T>(
    int? batchSize = null,
    Expression<Func<T, object>>[]? includes = null,
    CancellationToken cancellationToken = default) where T : class
  {
    var pageSize = batchSize ?? _defaultBatchSize;
    var results = new List<T>();
    var offset = 0;

    _logger.LogDebug("Querying all aggregates of type {Type} with batch size {BatchSize}", 
      typeof(T).Name, pageSize);

    await using var session = _documentStore.QuerySession();
    
    while (!cancellationToken.IsCancellationRequested)
    {
      var query = session.Query<T>();
      
      // Apply includes if specified
      // Note: Marten doesn't support includes in the same way as EF Core
      // For related data, use separate queries or store denormalized data
      if (includes != null && includes.Length > 0)
      {
        _logger.LogDebug("Include expressions provided but not directly supported by Marten. " +
                        "Consider using denormalized documents or separate queries for related data.");
      }

      var batch = await query
        .Skip(offset)
        .Take(pageSize)
        .ToListAsync(cancellationToken);

      if (!batch.Any())
      {
        break;
      }

      results.AddRange(batch);
      offset += batch.Count;

      _logger.LogDebug("Fetched {Count} aggregates, total: {Total}", 
        batch.Count, results.Count);

      // Yield to prevent blocking
      await Task.Yield();
    }

    _logger.LogInformation("Completed querying {Count} aggregates of type {Type}", 
      results.Count, typeof(T).Name);

    return results;
  }

  /// <summary>
  /// Query aggregates changed within a specific time range
  /// </summary>
  public async Task<List<T>> QueryChangedAsync<T>(
    DateTimeOffset from,
    DateTimeOffset to,
    string timestampProperty = "LastModified",
    int? batchSize = null,
    CancellationToken cancellationToken = default) where T : class
  {
    var pageSize = batchSize ?? _defaultBatchSize;
    var results = new List<T>();

    _logger.LogDebug("Querying changed aggregates of type {Type} from {From} to {To}", 
      typeof(T).Name, from, to);

    // Build dynamic expression for timestamp filtering
    var parameter = Expression.Parameter(typeof(T), "x");
    var property = Expression.Property(parameter, timestampProperty);
    
    // Convert property to DateTimeOffset if needed
    Expression dateTimeOffsetProperty;
    if (property.Type == typeof(DateTime))
    {
      var convertMethod = typeof(DateTimeOffset).GetMethod("op_Implicit", new[] { typeof(DateTime) });
      dateTimeOffsetProperty = Expression.Convert(property, typeof(DateTimeOffset), convertMethod);
    }
    else if (property.Type == typeof(DateTime?))
    {
      // Handle nullable DateTime
      var hasValue = Expression.Property(property, "HasValue");
      var value = Expression.Property(property, "Value");
      var convertMethod = typeof(DateTimeOffset).GetMethod("op_Implicit", new[] { typeof(DateTime) });
      var converted = Expression.Convert(value, typeof(DateTimeOffset), convertMethod);
      dateTimeOffsetProperty = Expression.Condition(
        hasValue,
        converted,
        Expression.Constant(DateTimeOffset.MinValue));
    }
    else
    {
      dateTimeOffsetProperty = property;
    }

    var fromConstant = Expression.Constant(from);
    var toConstant = Expression.Constant(to);
    
    var greaterThanOrEqual = Expression.GreaterThanOrEqual(dateTimeOffsetProperty, fromConstant);
    var lessThan = Expression.LessThan(dateTimeOffsetProperty, toConstant);
    var andExpression = Expression.AndAlso(greaterThanOrEqual, lessThan);
    
    var lambda = Expression.Lambda<Func<T, bool>>(andExpression, parameter);

    await using var session = _documentStore.QuerySession();
    
    // Note: We don't actually use the compiled query here since Marten handles expression compilation internally
    // The GetOrCreateCompiledQuery method is kept for future optimization if needed
    
    // Use compiled query for better performance
    var offset = 0;
    while (!cancellationToken.IsCancellationRequested)
    {
      var batch = await session.Query<T>()
        .Where(lambda)
        .Skip(offset)
        .Take(pageSize)
        .ToListAsync(cancellationToken);

      if (!batch.Any())
      {
        break;
      }

      results.AddRange(batch);
      offset += batch.Count;

      _logger.LogDebug("Fetched {Count} changed aggregates, total: {Total}", 
        batch.Count, results.Count);

      await Task.Yield();
    }

    _logger.LogInformation("Completed querying {Count} changed aggregates of type {Type}", 
      results.Count, typeof(T).Name);

    return results;
  }

  /// <summary>
  /// Query aggregates with custom filter expression
  /// </summary>
  public async Task<List<T>> QueryWithFilterAsync<T>(
    Expression<Func<T, bool>> filter,
    int? batchSize = null,
    Expression<Func<T, object>>? orderBy = null,
    CancellationToken cancellationToken = default) where T : class
  {
    var pageSize = batchSize ?? _defaultBatchSize;
    var results = new List<T>();

    _logger.LogDebug("Querying aggregates of type {Type} with custom filter", typeof(T).Name);

    await using var session = _documentStore.QuerySession();
    
    var offset = 0;
    while (!cancellationToken.IsCancellationRequested)
    {
      var query = session.Query<T>().Where(filter);
      
      if (orderBy != null)
      {
        query = query.OrderBy(orderBy) as IMartenQueryable<T> ?? query;
      }

      var batch = await query
        .Skip(offset)
        .Take(pageSize)
        .ToListAsync(cancellationToken);

      if (!batch.Any())
      {
        break;
      }

      results.AddRange(batch);
      offset += batch.Count;

      _logger.LogDebug("Fetched {Count} filtered aggregates, total: {Total}", 
        batch.Count, results.Count);

      await Task.Yield();
    }

    return results;
  }

  /// <summary>
  /// Query aggregates with projection to reduce data size
  /// </summary>
  public async Task<List<TProjection>> QueryWithProjectionAsync<T, TProjection>(
    Expression<Func<T, TProjection>> projection,
    Expression<Func<T, bool>>? filter = null,
    int? batchSize = null,
    CancellationToken cancellationToken = default) where T : class where TProjection : notnull
  {
    var pageSize = batchSize ?? _defaultBatchSize;
    var results = new List<TProjection>();

    _logger.LogDebug("Querying aggregates of type {Type} with projection to {ProjectionType}", 
      typeof(T).Name, typeof(TProjection).Name);

    await using var session = _documentStore.QuerySession();
    
    var offset = 0;
    while (!cancellationToken.IsCancellationRequested)
    {
      var query = session.Query<T>();
      
      if (filter != null)
      {
        query = query.Where(filter) as IMartenQueryable<T> ?? query;
      }

      var selected = query.Select(projection);
      var batch = await selected
        .Skip(offset)
        .Take(pageSize)
        .ToListAsync(cancellationToken);

      if (!batch.Any())
      {
        break;
      }

      results.AddRange(batch);
      offset += batch.Count;

      _logger.LogDebug("Fetched {Count} projected aggregates, total: {Total}", 
        batch.Count, results.Count);

      await Task.Yield();
    }

    return results;
  }

  /// <summary>
  /// Query aggregates by IDs for specific lookups
  /// </summary>
  public async Task<List<T>> QueryByIdsAsync<T>(
    IEnumerable<Guid> ids,
    CancellationToken cancellationToken = default) where T : class
  {
    var idList = ids.ToList();
    _logger.LogDebug("Querying {Count} aggregates of type {Type} by IDs", 
      idList.Count, typeof(T).Name);

    await using var session = _documentStore.QuerySession();
    
    // Batch IDs to avoid query size limits
    var results = new List<T>();
    const int idBatchSize = 1000;
    
    for (var i = 0; i < idList.Count; i += idBatchSize)
    {
      var batch = idList.Skip(i).Take(idBatchSize);
      var documents = await session.LoadManyAsync<T>(cancellationToken, batch.ToArray());
      results.AddRange(documents.Where(d => d != null)!);
    }

    _logger.LogInformation("Loaded {Count} aggregates of type {Type} by IDs", 
      results.Count, typeof(T).Name);

    return results;
  }

  /// <summary>
  /// Count aggregates matching a filter
  /// </summary>
  public async Task<long> CountAsync<T>(
    Expression<Func<T, bool>>? filter = null,
    CancellationToken cancellationToken = default) where T : class
  {
    await using var session = _documentStore.QuerySession();
    
    var query = session.Query<T>();
    
    if (filter != null)
    {
      query = query.Where(filter) as IMartenQueryable<T> ?? query;
    }

    var count = await query.CountAsync(cancellationToken);
    
    _logger.LogDebug("Counted {Count} aggregates of type {Type}", count, typeof(T).Name);
    
    return count;
  }

  /// <summary>
  /// Query distinct values for a specific property
  /// </summary>
  public async Task<List<TValue>> QueryDistinctAsync<T, TValue>(
    Expression<Func<T, TValue>> selector,
    Expression<Func<T, bool>>? filter = null,
    CancellationToken cancellationToken = default) where T : class where TValue : notnull
  {
    await using var session = _documentStore.QuerySession();
    
    var query = session.Query<T>();
    
    if (filter != null)
    {
      query = query.Where(filter) as IMartenQueryable<T> ?? query;
    }

    var selected = query.Select(selector);
    var distinctQuery = selected.Distinct();
    var resultList = await distinctQuery.ToListAsync(cancellationToken);

    _logger.LogDebug("Found {Count} distinct values for type {Type}", 
      resultList.Count, typeof(T).Name);

    return resultList.ToList();
  }

  /// <summary>
  /// Get or create a compiled query for better performance
  /// </summary>
  private ICompiledQuery<T> GetOrCreateCompiledQuery<T>(Expression<Func<T, bool>> filter) where T : class
  {
    var key = typeof(T);
    
    if (!_compiledQueries.TryGetValue(key, out var cachedQuery))
    {
      // Marten caches queries internally, but we can prepare the expression
      // for better reuse. This creates a wrapper that can be reused.
      var compiledFilter = filter.Compile();
      cachedQuery = new CompiledQueryWrapper<T>(filter, compiledFilter);
      _compiledQueries[key] = cachedQuery;
    }

    return (ICompiledQuery<T>)cachedQuery;
  }

  /// <summary>
  /// Clear compiled query cache
  /// </summary>
  public void ClearCompiledQueryCache()
  {
    _compiledQueries.Clear();
    _logger.LogDebug("Cleared compiled query cache");
  }
}