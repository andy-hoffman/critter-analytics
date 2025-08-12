using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Marten;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Generic exporter for aggregate snapshots
/// </summary>
public class GenericAggregateExporter : IAggregateExporter
{
  private readonly IDocumentStore _documentStore;
  private readonly AggregateQuery _aggregateQuery;
  private readonly SnapshotBuilder _snapshotBuilder;
  private readonly TypeDiscoveryService _typeDiscovery;
  private readonly IParquetWriter _parquetWriter;
  private readonly IStorageProvider _storageProvider;
  private readonly AnalyticsOptions _options;
  private readonly ILogger<GenericAggregateExporter> _logger;
  private readonly MethodInfo _exportSnapshotsInternalMethod;
  private readonly MethodInfo _exportChangedInternalMethod;

  public GenericAggregateExporter(
    IDocumentStore documentStore,
    AggregateQuery aggregateQuery,
    SnapshotBuilder snapshotBuilder,
    TypeDiscoveryService typeDiscovery,
    IParquetWriter parquetWriter,
    IStorageProvider storageProvider,
    AnalyticsOptions options,
    ILogger<GenericAggregateExporter> logger)
  {
    _documentStore = documentStore ?? throw new ArgumentNullException(nameof(documentStore));
    _aggregateQuery = aggregateQuery ?? throw new ArgumentNullException(nameof(aggregateQuery));
    _snapshotBuilder = snapshotBuilder ?? throw new ArgumentNullException(nameof(snapshotBuilder));
    _typeDiscovery = typeDiscovery ?? throw new ArgumentNullException(nameof(typeDiscovery));
    _parquetWriter = parquetWriter ?? throw new ArgumentNullException(nameof(parquetWriter));
    _storageProvider = storageProvider ?? throw new ArgumentNullException(nameof(storageProvider));
    _options = options ?? throw new ArgumentNullException(nameof(options));
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    // Cache reflection for generic method invocation
    _exportSnapshotsInternalMethod = GetType()
      .GetMethod(nameof(ExportSnapshotsInternal), BindingFlags.NonPublic | BindingFlags.Instance)!;
    _exportChangedInternalMethod = GetType()
      .GetMethod(nameof(ExportChangedInternal), BindingFlags.NonPublic | BindingFlags.Instance)!;
  }

  /// <inheritdoc/>
  public async Task<ComponentExportResult> ExportSnapshots<T>(
    CancellationToken cancellationToken = default) where T : class
  {
    return await ExportSnapshotsInternal<T>(cancellationToken);
  }

  /// <inheritdoc/>
  public async Task<ComponentExportResult> ExportChanged<T>(
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken = default) where T : class
  {
    return await ExportChangedInternal<T>(from, to, cancellationToken);
  }

  /// <inheritdoc/>
  public async Task<IReadOnlyList<ComponentExportResult>> ExportMultipleSnapshots(
    IEnumerable<Type> aggregateTypes,
    CancellationToken cancellationToken = default)
  {
    var results = new List<ComponentExportResult>();
    var typeList = aggregateTypes.ToList();

    _logger.LogInformation("Starting export of {Count} aggregate types", typeList.Count);

    // Export types in parallel with controlled concurrency
    var semaphore = new SemaphoreSlim(_options.Performance.MaxParallelExports);
    var tasks = typeList.Select(async type =>
    {
      await semaphore.WaitAsync(cancellationToken);
      try
      {
        return await ExportSnapshotsForType(type, cancellationToken);
      }
      finally
      {
        semaphore.Release();
      }
    });

    var exportResults = await Task.WhenAll(tasks);
    results.AddRange(exportResults);

    _logger.LogInformation("Completed export of {Count} aggregate types with {SuccessCount} successes",
      typeList.Count, results.Count(r => r.Success));

    return results;
  }

  /// <inheritdoc/>
  public async Task<IReadOnlyList<ComponentExportResult>> ExportMultipleChanged(
    IEnumerable<Type> aggregateTypes,
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken = default)
  {
    var results = new List<ComponentExportResult>();
    var typeList = aggregateTypes.ToList();

    _logger.LogInformation("Starting incremental export of {Count} aggregate types from {From} to {To}",
      typeList.Count, from, to);

    // Export types in parallel with controlled concurrency
    var semaphore = new SemaphoreSlim(_options.Performance.MaxParallelExports);
    var tasks = typeList.Select(async type =>
    {
      await semaphore.WaitAsync(cancellationToken);
      try
      {
        return await ExportChangedForType(type, from, to, cancellationToken);
      }
      finally
      {
        semaphore.Release();
      }
    });

    var exportResults = await Task.WhenAll(tasks);
    results.AddRange(exportResults);

    _logger.LogInformation("Completed incremental export of {Count} aggregate types with {SuccessCount} successes",
      typeList.Count, results.Count(r => r.Success));

    return results;
  }

  /// <summary>
  /// Export snapshots for a specific type using reflection
  /// </summary>
  private async Task<ComponentExportResult> ExportSnapshotsForType(
    Type aggregateType,
    CancellationToken cancellationToken)
  {
    try
    {
      var genericMethod = _exportSnapshotsInternalMethod.MakeGenericMethod(aggregateType);
      var task = (Task<ComponentExportResult>)genericMethod.Invoke(
        this, new object[] { cancellationToken })!;
      return await task;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to export snapshots for type {Type}", aggregateType.Name);
      return new ComponentExportResult
      {
        Success = false,
        Type = $"AggregateSnapshots.{aggregateType.Name}",
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = TimeSpan.Zero
      };
    }
  }

  /// <summary>
  /// Export changed aggregates for a specific type using reflection
  /// </summary>
  private async Task<ComponentExportResult> ExportChangedForType(
    Type aggregateType,
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken)
  {
    try
    {
      var genericMethod = _exportChangedInternalMethod.MakeGenericMethod(aggregateType);
      var task = (Task<ComponentExportResult>)genericMethod.Invoke(
        this, new object[] { from, to, cancellationToken })!;
      return await task;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Failed to export changed aggregates for type {Type}", aggregateType.Name);
      return new ComponentExportResult
      {
        Success = false,
        Type = $"AggregateChanges.{aggregateType.Name}",
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = TimeSpan.Zero
      };
    }
  }

  /// <summary>
  /// Internal implementation for exporting snapshots
  /// </summary>
  private async Task<ComponentExportResult> ExportSnapshotsInternal<T>(
    CancellationToken cancellationToken) where T : class
  {
    var stopwatch = Stopwatch.StartNew();
    var typeName = typeof(T).Name;
    
    try
    {
      _logger.LogInformation("Starting snapshot export for type {Type}", typeName);

      // Query all aggregates with paging
      var aggregates = await _aggregateQuery.QueryAllAsync<T>(
        batchSize: _options.Performance.QueryBatchSize,
        cancellationToken: cancellationToken);

      if (!aggregates.Any())
      {
        _logger.LogInformation("No aggregates found for type {Type}", typeName);
        return new ComponentExportResult
        {
          Success = true,
          Type = $"AggregateSnapshots.{typeName}",
          RecordCount = 0,
          Duration = stopwatch.Elapsed
        };
      }

      // Build snapshots with metadata
      var snapshots = _snapshotBuilder.BuildSnapshots(
        aggregates,
        includeMetadata: true,
        includeProperties: _options.AggregateExport?.IncludeProperties?.ToHashSet(),
        excludeProperties: _options.AggregateExport?.ExcludeProperties?.ToHashSet());

      // Prepare for Parquet export
      var exportData = PrepareSnapshotsForExport(snapshots);

      // Write to Parquet
      var partitionInfo = new PartitionInfo
      {
        EventType = typeName,
        Timestamp = DateTimeOffset.UtcNow,
        CustomPartitions = new Dictionary<string, string>
        {
          ["export_type"] = "full_snapshot",
          ["date"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd")
        }
      };

      var filePath = await _parquetWriter.WriteAsync(
        exportData,
        partitionInfo,
        cancellationToken);

      stopwatch.Stop();

      _logger.LogInformation("Successfully exported {Count} snapshots for type {Type} in {Duration}ms",
        snapshots.Count, typeName, stopwatch.ElapsedMilliseconds);

      return new ComponentExportResult
      {
        Success = true,
        Type = $"AggregateSnapshots.{typeName}",
        RecordCount = snapshots.Count,
        FilePaths = new List<string> { filePath },
        Duration = stopwatch.Elapsed,
        Metadata = new Dictionary<string, object>
        {
          ["aggregate_type"] = typeName,
          ["export_timestamp"] = DateTimeOffset.UtcNow,
          ["include_metadata"] = true
        }
      };
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Failed to export snapshots for type {Type}", typeName);
      
      return new ComponentExportResult
      {
        Success = false,
        Type = $"AggregateSnapshots.{typeName}",
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed
      };
    }
  }

  /// <summary>
  /// Internal implementation for exporting changed aggregates
  /// </summary>
  private async Task<ComponentExportResult> ExportChangedInternal<T>(
    DateTimeOffset from,
    DateTimeOffset to,
    CancellationToken cancellationToken) where T : class
  {
    var stopwatch = Stopwatch.StartNew();
    var typeName = typeof(T).Name;
    
    try
    {
      _logger.LogInformation("Starting incremental export for type {Type} from {From} to {To}",
        typeName, from, to);

      // Determine timestamp property for the type
      var timestampProperty = DetermineTimestampProperty<T>();

      // Query changed aggregates
      var aggregates = await _aggregateQuery.QueryChangedAsync<T>(
        from,
        to,
        timestampProperty,
        batchSize: _options.Performance.QueryBatchSize,
        cancellationToken: cancellationToken);

      if (!aggregates.Any())
      {
        _logger.LogInformation("No changed aggregates found for type {Type} in the specified range", typeName);
        return new ComponentExportResult
        {
          Success = true,
          Type = $"AggregateChanges.{typeName}",
          RecordCount = 0,
          Duration = stopwatch.Elapsed
        };
      }

      // Build snapshots
      var snapshots = _snapshotBuilder.BuildSnapshots(
        aggregates,
        includeMetadata: true);

      // Prepare for export
      var exportData = PrepareSnapshotsForExport(snapshots);

      // Write to Parquet with incremental partition
      var partitionInfo = new PartitionInfo
      {
        EventType = typeName,
        Timestamp = to,
        CustomPartitions = new Dictionary<string, string>
        {
          ["export_type"] = "incremental",
          ["from_date"] = from.ToString("yyyy-MM-dd-HH"),
          ["to_date"] = to.ToString("yyyy-MM-dd-HH")
        }
      };

      var filePath = await _parquetWriter.WriteAsync(
        exportData,
        partitionInfo,
        cancellationToken);

      stopwatch.Stop();

      _logger.LogInformation("Successfully exported {Count} changed aggregates for type {Type} in {Duration}ms",
        aggregates.Count, typeName, stopwatch.ElapsedMilliseconds);

      return new ComponentExportResult
      {
        Success = true,
        Type = $"AggregateChanges.{typeName}",
        RecordCount = aggregates.Count,
        FilePaths = new List<string> { filePath },
        Duration = stopwatch.Elapsed,
        Metadata = new Dictionary<string, object>
        {
          ["aggregate_type"] = typeName,
          ["from_timestamp"] = from,
          ["to_timestamp"] = to,
          ["export_type"] = "incremental"
        }
      };
    }
    catch (Exception ex)
    {
      stopwatch.Stop();
      _logger.LogError(ex, "Failed to export changed aggregates for type {Type}", typeName);
      
      return new ComponentExportResult
      {
        Success = false,
        Type = $"AggregateChanges.{typeName}",
        RecordCount = 0,
        ErrorMessage = ex.Message,
        Duration = stopwatch.Elapsed
      };
    }
  }

  /// <summary>
  /// Determine the timestamp property for a type
  /// </summary>
  private string DetermineTimestampProperty<T>() where T : class
  {
    var type = typeof(T);
    var timestampProperties = new[] 
    { 
      "LastModified", 
      "ModifiedAt", 
      "UpdatedAt", 
      "Timestamp", 
      "LastUpdated" 
    };

    foreach (var propName in timestampProperties)
    {
      var property = type.GetProperty(propName);
      if (property != null && 
          (property.PropertyType == typeof(DateTime) ||
           property.PropertyType == typeof(DateTime?) ||
           property.PropertyType == typeof(DateTimeOffset) ||
           property.PropertyType == typeof(DateTimeOffset?)))
      {
        return propName;
      }
    }

    // Fallback to LastModified if no property found
    _logger.LogWarning("No timestamp property found for type {Type}, using default 'LastModified'", type.Name);
    return "LastModified";
  }

  /// <summary>
  /// Prepare snapshots for Parquet export
  /// </summary>
  private List<Dictionary<string, object?>> PrepareSnapshotsForExport<T>(
    List<AggregateSnapshot<T>> snapshots) where T : class
  {
    var exportData = new List<Dictionary<string, object?>>();

    foreach (var snapshot in snapshots)
    {
      // Flatten the snapshot for Parquet
      var flattened = _snapshotBuilder.BuildFlattenedSnapshots(
        new[] { snapshot.Data },
        includeMetadata: true,
        maxDepth: _options.AggregateExport?.MaxFlatteningDepth ?? 3).First();

      // Add snapshot metadata
      flattened["__snapshot_id"] = snapshot.Id;
      flattened["__snapshot_version"] = snapshot.Version;
      flattened["__snapshot_timestamp"] = snapshot.SnapshotTimestamp;
      flattened["__last_modified"] = snapshot.LastModified;

      exportData.Add(flattened);
    }

    return exportData;
  }

  /// <summary>
  /// Auto-discover and export all aggregate types
  /// </summary>
  public async Task<IReadOnlyList<ComponentExportResult>> ExportAllDiscoveredAggregates(
    Assembly[] assemblies,
    bool fullExport = true,
    DateTimeOffset? from = null,
    DateTimeOffset? to = null,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Starting auto-discovery export for {Count} assemblies", assemblies.Length);

    // Discover aggregate types
    var aggregateTypes = _typeDiscovery.DiscoverAggregateTypes(assemblies);

    if (!aggregateTypes.Any())
    {
      _logger.LogWarning("No aggregate types discovered in provided assemblies");
      return new List<ComponentExportResult>();
    }

    _logger.LogInformation("Discovered {Count} aggregate types for export", aggregateTypes.Count);

    // Export based on mode
    if (fullExport)
    {
      return await ExportMultipleSnapshots(aggregateTypes, cancellationToken);
    }
    else
    {
      if (!from.HasValue || !to.HasValue)
      {
        throw new ArgumentException("From and To timestamps are required for incremental export");
      }

      return await ExportMultipleChanged(aggregateTypes, from.Value, to.Value, cancellationToken);
    }
  }

  /// <summary>
  /// Streams aggregate snapshots without loading all data into memory
  /// </summary>
  public async IAsyncEnumerable<T> StreamSnapshotsAsync<T>(
    [EnumeratorCancellation] CancellationToken cancellationToken = default) 
    where T : class
  {
    var typeName = typeof(T).Name;
    _logger.LogDebug("Starting streaming snapshots export for type {Type}", typeName);
    
    var processedCount = 0;
    var batchSize = _options.Performance.QueryBatchSize;
    var offset = 0;
    
    while (!cancellationToken.IsCancellationRequested)
    {
      IReadOnlyList<T> batchResult;
      
      try
      {
        // Use existing QueryAllAsync but process in smaller batches
        await using var session = _documentStore.QuerySession();
        batchResult = await session.Query<T>()
          .Skip(offset)
          .Take(batchSize)
          .ToListAsync(cancellationToken);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error querying aggregates for type {Type}", typeName);
        yield break;
      }
        
      if (!batchResult.Any())
        break;
        
      foreach (var aggregate in batchResult)
      {
        cancellationToken.ThrowIfCancellationRequested();
        yield return aggregate;
        processedCount++;
      }
      
      offset += batchResult.Count;
      
      // If batch was smaller than batch size, we've reached the end
      if (batchResult.Count < batchSize)
        break;
        
      _logger.LogTrace("Streamed batch of {Count} aggregates for type {Type}", 
        batchResult.Count, typeName);
    }
    
    _logger.LogDebug("Streaming snapshots completed for type {Type}. Processed {Count} aggregates", 
      typeName, processedCount);
  }

  /// <summary>
  /// Streams aggregates that have changed within the specified time range
  /// </summary>
  public async IAsyncEnumerable<T> StreamChangedAsync<T>(
    DateTimeOffset from,
    DateTimeOffset to,
    [EnumeratorCancellation] CancellationToken cancellationToken = default) 
    where T : class
  {
    var typeName = typeof(T).Name;
    _logger.LogDebug("Starting streaming changed aggregates export for type {Type} from {From} to {To}", 
      typeName, from, to);
    
    var processedCount = 0;
    var batchSize = _options.Performance.QueryBatchSize;
    
    // Determine timestamp property for the type
    var timestampProperty = DetermineTimestampProperty<T>();
    
    // Use existing QueryChangedAsync and stream the results
    List<T> allResults;
    try
    {
      allResults = await _aggregateQuery.QueryChangedAsync<T>(
        from, to, timestampProperty, null, cancellationToken);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error querying changed aggregates for type {Type}", typeName);
      yield break;
    }
    
    // Stream the results in batches to avoid memory issues
    for (int i = 0; i < allResults.Count; i += batchSize)
    {
      var batch = allResults.Skip(i).Take(batchSize);
      
      foreach (var aggregate in batch)
      {
        cancellationToken.ThrowIfCancellationRequested();
        yield return aggregate;
        processedCount++;
      }
      
      _logger.LogTrace("Streamed batch of changed aggregates for type {Type}, total processed: {Count}", 
        typeName, processedCount);
    }
    
    _logger.LogDebug("Streaming changed aggregates completed for type {Type}. Processed {Count} aggregates", 
      typeName, processedCount);
  }

  /// <summary>
  /// Helper method to extract timestamp from aggregate using reflection
  /// </summary>
  private bool TryGetTimestampFromAggregate<T>(T aggregate, string timestampProperty, out DateTimeOffset timestamp)
    where T : class
  {
    timestamp = DateTimeOffset.MinValue;
    
    try
    {
      var property = typeof(T).GetProperty(timestampProperty);
      if (property == null)
        return false;
        
      var value = property.GetValue(aggregate);
      
      if (value == null)
        return false;
        
      if (value is DateTime dt)
      {
        timestamp = new DateTimeOffset(dt, TimeSpan.Zero);
        return true;
      }
      
      if (value is DateTimeOffset dto)
      {
        timestamp = dto;
        return true;
      }
      
      // Handle nullable types
      var type = value.GetType();
      if (type == typeof(DateTime?))
      {
        var nullableDateTime = (DateTime?)value;
        if (nullableDateTime.HasValue)
        {
          timestamp = new DateTimeOffset(nullableDateTime.Value, TimeSpan.Zero);
          return true;
        }
      }
      
      if (type == typeof(DateTimeOffset?))
      {
        var nullableDateTimeOffset = (DateTimeOffset?)value;
        if (nullableDateTimeOffset.HasValue)
        {
          timestamp = nullableDateTimeOffset.Value;
          return true;
        }
      }
      
      return false;
    }
    catch
    {
      return false;
    }
  }
}

/// <summary>
/// Interface for entities with an Id property for pagination
/// </summary>
public interface IHasId
{
  Guid Id { get; }
}