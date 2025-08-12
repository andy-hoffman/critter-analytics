using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Builds aggregate snapshots with metadata for export
/// </summary>
public class SnapshotBuilder
{
  private readonly ILogger<SnapshotBuilder> _logger;
  private readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();
  private readonly ConcurrentDictionary<Type, PropertyInfo?> _versionPropertyCache = new();
  private readonly ConcurrentDictionary<Type, PropertyInfo?> _timestampPropertyCache = new();

  public SnapshotBuilder(ILogger<SnapshotBuilder> logger)
  {
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
  }

  /// <summary>
  /// Build snapshots from aggregates with metadata
  /// </summary>
  public List<AggregateSnapshot<T>> BuildSnapshots<T>(
    IEnumerable<T> aggregates,
    bool includeMetadata = true,
    HashSet<string>? includeProperties = null,
    HashSet<string>? excludeProperties = null) where T : class
  {
    var snapshots = new List<AggregateSnapshot<T>>();
    var aggregateType = typeof(T);

    _logger.LogDebug("Building snapshots for {Type} aggregates", aggregateType.Name);

    foreach (var aggregate in aggregates)
    {
      var snapshot = BuildSnapshot(aggregate, includeMetadata, includeProperties, excludeProperties);
      snapshots.Add(snapshot);
    }

    _logger.LogDebug("Built {Count} snapshots for {Type}", snapshots.Count, aggregateType.Name);

    return snapshots;
  }

  /// <summary>
  /// Build a single snapshot with metadata
  /// </summary>
  public AggregateSnapshot<T> BuildSnapshot<T>(
    T aggregate,
    bool includeMetadata = true,
    HashSet<string>? includeProperties = null,
    HashSet<string>? excludeProperties = null) where T : class
  {
    var snapshot = new AggregateSnapshot<T>
    {
      Data = aggregate,
      Type = typeof(T).Name,
      SnapshotTimestamp = DateTimeOffset.UtcNow
    };

    if (includeMetadata)
    {
      ExtractMetadata(aggregate, snapshot);
    }

    // Apply property filtering if specified
    if (includeProperties != null || excludeProperties != null)
    {
      snapshot.FilteredData = FilterProperties(aggregate, includeProperties, excludeProperties);
    }

    return snapshot;
  }

  /// <summary>
  /// Build flattened snapshots for simpler Parquet structure
  /// </summary>
  public List<Dictionary<string, object?>> BuildFlattenedSnapshots<T>(
    IEnumerable<T> aggregates,
    bool includeMetadata = true,
    int maxDepth = 3) where T : class
  {
    var flattened = new List<Dictionary<string, object?>>();

    foreach (var aggregate in aggregates)
    {
      var flat = FlattenObject(aggregate, maxDepth);
      
      if (includeMetadata)
      {
        AddMetadataToFlattened(aggregate, flat);
      }

      flattened.Add(flat);
    }

    _logger.LogDebug("Built {Count} flattened snapshots", flattened.Count);

    return flattened;
  }

  /// <summary>
  /// Extract metadata from aggregate
  /// </summary>
  private void ExtractMetadata<T>(T aggregate, AggregateSnapshot<T> snapshot) where T : class
  {
    var type = typeof(T);

    // Extract ID if available
    var idProperty = GetPropertyCached(type, "Id", "AggregateId", "EntityId");
    if (idProperty != null)
    {
      var idValue = idProperty.GetValue(aggregate);
      snapshot.Id = idValue switch
      {
        Guid guid => guid,
        string str when Guid.TryParse(str, out var guid) => guid,
        _ => null
      };
    }

    // Extract version
    var versionProperty = GetVersionProperty(type);
    if (versionProperty != null)
    {
      var versionValue = versionProperty.GetValue(aggregate);
      snapshot.Version = versionValue switch
      {
        long l => l,
        int i => i,
        _ => null
      };
    }

    // Extract last modified timestamp
    var timestampProperty = GetTimestampProperty(type);
    if (timestampProperty != null)
    {
      var timestampValue = timestampProperty.GetValue(aggregate);
      snapshot.LastModified = timestampValue switch
      {
        DateTimeOffset dto => dto,
        DateTime dt => new DateTimeOffset(dt),
        _ => null
      };
    }

    // Extract type hierarchy
    snapshot.TypeHierarchy = GetTypeHierarchy(type);
  }

  /// <summary>
  /// Get version property with caching
  /// </summary>
  private PropertyInfo? GetVersionProperty(Type type)
  {
    return _versionPropertyCache.GetOrAdd(type, t =>
      GetPropertyCached(t, "Version", "AggregateVersion", "EventVersion", "VersionNumber"));
  }

  /// <summary>
  /// Get timestamp property with caching
  /// </summary>
  private PropertyInfo? GetTimestampProperty(Type type)
  {
    return _timestampPropertyCache.GetOrAdd(type, t =>
      GetPropertyCached(t, "LastModified", "ModifiedAt", "UpdatedAt", "Timestamp", "LastUpdated"));
  }

  /// <summary>
  /// Get property by multiple possible names
  /// </summary>
  private PropertyInfo? GetPropertyCached(Type type, params string[] propertyNames)
  {
    var properties = GetPropertiesCached(type);
    
    foreach (var name in propertyNames)
    {
      var property = properties.FirstOrDefault(p => 
        p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
      
      if (property != null)
      {
        return property;
      }
    }

    return null;
  }

  /// <summary>
  /// Get all properties with caching
  /// </summary>
  private PropertyInfo[] GetPropertiesCached(Type type)
  {
    return _propertyCache.GetOrAdd(type, t => 
      t.GetProperties(BindingFlags.Public | BindingFlags.Instance));
  }

  /// <summary>
  /// Filter properties based on include/exclude lists
  /// </summary>
  private Dictionary<string, object?> FilterProperties<T>(
    T aggregate,
    HashSet<string>? includeProperties,
    HashSet<string>? excludeProperties) where T : class
  {
    var filtered = new Dictionary<string, object?>();
    var properties = GetPropertiesCached(typeof(T));

    foreach (var property in properties)
    {
      // Skip if not in include list (if specified)
      if (includeProperties != null && !includeProperties.Contains(property.Name))
      {
        continue;
      }

      // Skip if in exclude list
      if (excludeProperties != null && excludeProperties.Contains(property.Name))
      {
        continue;
      }

      try
      {
        var value = property.GetValue(aggregate);
        filtered[property.Name] = value;
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to get value for property {Property}", property.Name);
        filtered[property.Name] = null;
      }
    }

    return filtered;
  }

  /// <summary>
  /// Flatten object to dictionary for Parquet export
  /// </summary>
  private Dictionary<string, object?> FlattenObject(object obj, int maxDepth, string prefix = "")
  {
    var result = new Dictionary<string, object?>();
    
    if (obj == null || maxDepth <= 0)
    {
      return result;
    }

    var type = obj.GetType();
    
    // Handle primitive types and strings
    if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal) || 
        type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(Guid))
    {
      result[string.IsNullOrEmpty(prefix) ? "Value" : prefix] = obj;
      return result;
    }

    // Handle collections
    if (obj is System.Collections.IEnumerable enumerable && !(obj is string))
    {
      var index = 0;
      foreach (var item in enumerable)
      {
        var itemKey = string.IsNullOrEmpty(prefix) ? $"[{index}]" : $"{prefix}[{index}]";
        
        // For simple types or when maxDepth is 1, store directly
        if (item == null)
        {
          result[itemKey] = null;
        }
        else if (item.GetType().IsPrimitive || item is string || item is decimal || 
                 item is DateTime || item is DateTimeOffset || item is Guid || maxDepth <= 1)
        {
          result[itemKey] = item;
        }
        else
        {
          // For complex types, recurse
          var itemFlattened = FlattenObject(item, maxDepth - 1, itemKey);
          foreach (var kvp in itemFlattened)
          {
            result[kvp.Key] = kvp.Value;
          }
        }
        
        index++;
        if (index >= 100) // Limit array expansion
        {
          var truncatedKey = string.IsNullOrEmpty(prefix) ? "_truncated" : $"{prefix}_truncated";
          result[truncatedKey] = true;
          break;
        }
      }
      
      return result;
    }

    // Handle complex objects
    var properties = GetPropertiesCached(type);
    
    foreach (var property in properties)
    {
      try
      {
        var value = property.GetValue(obj);
        var propertyName = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";
        
        if (value == null)
        {
          result[propertyName] = null;
        }
        else if (IsSimpleType(property.PropertyType))
        {
          result[propertyName] = value;
        }
        else if (maxDepth > 1)
        {
          var nested = FlattenObject(value, maxDepth - 1, propertyName);
          foreach (var kvp in nested)
          {
            result[kvp.Key] = kvp.Value;
          }
        }
        else
        {
          // Max depth reached, just store type name
          result[propertyName] = $"[{property.PropertyType.Name}]";
        }
      }
      catch (Exception ex)
      {
        _logger.LogWarning(ex, "Failed to flatten property {Property}", property.Name);
        result[$"{prefix}.{property.Name}_error"] = ex.Message;
      }
    }

    return result;
  }

  /// <summary>
  /// Add metadata fields to flattened dictionary
  /// </summary>
  private void AddMetadataToFlattened<T>(T aggregate, Dictionary<string, object?> flattened) where T : class
  {
    var type = typeof(T);
    
    // Add type information
    flattened["__type"] = type.Name;
    flattened["__fullType"] = type.FullName;
    flattened["__snapshotTimestamp"] = DateTimeOffset.UtcNow;

    // Extract standard metadata fields
    var idProperty = GetPropertyCached(type, "Id", "AggregateId", "EntityId");
    if (idProperty != null)
    {
      flattened["__id"] = idProperty.GetValue(aggregate);
    }

    var versionProperty = GetVersionProperty(type);
    if (versionProperty != null)
    {
      flattened["__version"] = versionProperty.GetValue(aggregate);
    }

    var timestampProperty = GetTimestampProperty(type);
    if (timestampProperty != null)
    {
      flattened["__lastModified"] = timestampProperty.GetValue(aggregate);
    }
  }

  /// <summary>
  /// Check if type is simple (primitive, string, datetime, etc.)
  /// </summary>
  private bool IsSimpleType(Type type)
  {
    return type.IsPrimitive ||
           type == typeof(string) ||
           type == typeof(decimal) ||
           type == typeof(DateTime) ||
           type == typeof(DateTimeOffset) ||
           type == typeof(TimeSpan) ||
           type == typeof(Guid) ||
           type.IsEnum ||
           (Nullable.GetUnderlyingType(type)?.IsPrimitive ?? false) ||
           Nullable.GetUnderlyingType(type) == typeof(decimal) ||
           Nullable.GetUnderlyingType(type) == typeof(DateTime) ||
           Nullable.GetUnderlyingType(type) == typeof(DateTimeOffset) ||
           Nullable.GetUnderlyingType(type) == typeof(Guid);
  }

  /// <summary>
  /// Get type hierarchy for an aggregate
  /// </summary>
  private List<string> GetTypeHierarchy(Type type)
  {
    var hierarchy = new List<string>();
    var current = type;
    
    while (current != null && current != typeof(object))
    {
      hierarchy.Add(current.Name);
      current = current.BaseType;
    }
    
    return hierarchy;
  }

  /// <summary>
  /// Clear property cache
  /// </summary>
  public void ClearCache()
  {
    _propertyCache.Clear();
    _versionPropertyCache.Clear();
    _timestampPropertyCache.Clear();
    _logger.LogDebug("Cleared snapshot builder cache");
  }
}

/// <summary>
/// Represents a snapshot of an aggregate with metadata
/// </summary>
public class AggregateSnapshot<T> where T : class
{
  public required T Data { get; init; }
  public required string Type { get; init; }
  public Guid? Id { get; set; }
  public long? Version { get; set; }
  public DateTimeOffset? LastModified { get; set; }
  public DateTimeOffset SnapshotTimestamp { get; set; }
  public List<string> TypeHierarchy { get; set; } = new();
  public Dictionary<string, object?>? FilteredData { get; set; }
}