using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Service for discovering aggregate types for automatic exports
/// </summary>
public class TypeDiscoveryService
{
  private readonly ILogger<TypeDiscoveryService> _logger;
  private readonly ConcurrentDictionary<string, List<Type>> _typeCache = new();
  private readonly TypeDiscoveryOptions _options;

  public TypeDiscoveryService(
    ILogger<TypeDiscoveryService> logger,
    TypeDiscoveryOptions? options = null)
  {
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    _options = options ?? new TypeDiscoveryOptions();
  }

  /// <summary>
  /// Discover aggregate types from specified assemblies
  /// </summary>
  public List<Type> DiscoverAggregateTypes(params Assembly[] assemblies)
  {
    var cacheKey = string.Join(",", assemblies.Select(a => a.FullName));
    
    return _typeCache.GetOrAdd(cacheKey, _ =>
    {
      var types = new List<Type>();
      
      foreach (var assembly in assemblies)
      {
        try
        {
          var assemblyTypes = DiscoverTypesInAssembly(assembly);
          types.AddRange(assemblyTypes);
        }
        catch (Exception ex)
        {
          _logger.LogError(ex, "Failed to discover types in assembly {Assembly}", 
            assembly.FullName);
        }
      }
      
      _logger.LogInformation("Discovered {Count} aggregate types in {AssemblyCount} assemblies", 
        types.Count, assemblies.Length);
      
      return types;
    });
  }

  /// <summary>
  /// Discover types in a specific assembly
  /// </summary>
  private List<Type> DiscoverTypesInAssembly(Assembly assembly)
  {
    var types = new List<Type>();
    
    _logger.LogDebug("Scanning assembly {Assembly} for aggregate types", assembly.FullName);
    
    try
    {
      var assemblyTypes = assembly.GetTypes()
        .Where(t => IsAggregateType(t))
        .ToList();
      
      types.AddRange(assemblyTypes);
      
      _logger.LogDebug("Found {Count} aggregate types in assembly {Assembly}", 
        assemblyTypes.Count, assembly.FullName);
    }
    catch (ReflectionTypeLoadException ex)
    {
      // Handle partial loading failures
      var loadedTypes = ex.Types
        .Where(t => t != null && IsAggregateType(t))
        .Cast<Type>()
        .ToList();
      
      types.AddRange(loadedTypes);
      
      _logger.LogWarning("Partial type loading from assembly {Assembly}: {LoadedCount} types loaded", 
        assembly.FullName, loadedTypes.Count);
    }
    
    return types;
  }

  /// <summary>
  /// Determine if a type is an aggregate based on discovery rules
  /// </summary>
  private bool IsAggregateType(Type type)
  {
    // Skip if type doesn't meet basic criteria
    if (!type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition || 
        type.IsInterface || type.IsEnum || type.IsValueType)
    {
      return false;
    }

    // Check namespace filters
    if (!IsInAllowedNamespace(type))
    {
      return false;
    }

    // Check exclude patterns
    if (IsExcluded(type))
    {
      return false;
    }

    // Check for marker attribute
    if (_options.RequireAttribute)
    {
      if (!HasAggregateAttribute(type))
      {
        return false;
      }
    }

    // Check naming convention
    if (_options.UseNamingConvention)
    {
      if (!MatchesNamingConvention(type))
      {
        return false;
      }
    }

    // Check base type requirements
    if (_options.BaseTypes.Any())
    {
      if (!InheritsFromBaseType(type))
      {
        return false;
      }
    }

    // Check interface requirements
    if (_options.RequiredInterfaces.Any())
    {
      if (!ImplementsRequiredInterfaces(type))
      {
        return false;
      }
    }

    // Additional validation
    if (_options.CustomValidator != null)
    {
      if (!_options.CustomValidator(type))
      {
        return false;
      }
    }

    return true;
  }

  /// <summary>
  /// Check if type is in allowed namespace
  /// </summary>
  private bool IsInAllowedNamespace(Type type)
  {
    if (!_options.NamespacePatterns.Any())
    {
      return true; // No namespace filtering
    }

    var typeNamespace = type.Namespace ?? string.Empty;
    
    return _options.NamespacePatterns.Any(pattern => 
      Regex.IsMatch(typeNamespace, pattern, RegexOptions.IgnoreCase));
  }

  /// <summary>
  /// Check if type matches exclude patterns
  /// </summary>
  private bool IsExcluded(Type type)
  {
    // Check type name exclude patterns
    if (_options.ExcludePatterns.Any(pattern => 
      Regex.IsMatch(type.Name, pattern, RegexOptions.IgnoreCase)))
    {
      return true;
    }

    // Check namespace exclude patterns
    var typeNamespace = type.Namespace ?? string.Empty;
    if (_options.ExcludeNamespaces.Any(ns => 
      typeNamespace.StartsWith(ns, StringComparison.OrdinalIgnoreCase)))
    {
      return true;
    }

    return false;
  }

  /// <summary>
  /// Check if type has aggregate marker attribute
  /// </summary>
  private bool HasAggregateAttribute(Type type)
  {
    // Check for common aggregate attributes
    var attributeNames = new[]
    {
      "AggregateAttribute",
      "AggregateRootAttribute",
      "ExportableAttribute",
      "AnalyticsExportAttribute"
    };

    return type.GetCustomAttributes(true)
      .Any(attr => attributeNames.Contains(attr.GetType().Name));
  }

  /// <summary>
  /// Check if type matches naming convention
  /// </summary>
  private bool MatchesNamingConvention(Type type)
  {
    var patterns = _options.NamingPatterns.Any() 
      ? _options.NamingPatterns 
      : new List<string> { ".*Aggregate$", ".*Entity$", ".*Root$" };

    return patterns.Any(pattern => 
      Regex.IsMatch(type.Name, pattern, RegexOptions.IgnoreCase));
  }

  /// <summary>
  /// Check if type inherits from required base types
  /// </summary>
  private bool InheritsFromBaseType(Type type)
  {
    var baseType = type.BaseType;
    
    while (baseType != null && baseType != typeof(object))
    {
      if (_options.BaseTypes.Contains(baseType))
      {
        return true;
      }
      
      // Check if it matches by name (for generic types)
      if (baseType.IsGenericType)
      {
        var genericTypeDef = baseType.GetGenericTypeDefinition();
        if (_options.BaseTypes.Contains(genericTypeDef))
        {
          return true;
        }
      }
      
      baseType = baseType.BaseType;
    }
    
    return false;
  }

  /// <summary>
  /// Check if type implements required interfaces
  /// </summary>
  private bool ImplementsRequiredInterfaces(Type type)
  {
    var interfaces = type.GetInterfaces();
    
    return _options.RequiredInterfaces.All(required =>
      interfaces.Any(i => 
        i == required || 
        (i.IsGenericType && i.GetGenericTypeDefinition() == required)));
  }

  /// <summary>
  /// Get aggregate types grouped by category
  /// </summary>
  public Dictionary<string, List<Type>> GetAggregateTypesByCategory(params Assembly[] assemblies)
  {
    var allTypes = DiscoverAggregateTypes(assemblies);
    var categorized = new Dictionary<string, List<Type>>();

    foreach (var type in allTypes)
    {
      var category = DetermineCategory(type);
      
      if (!categorized.ContainsKey(category))
      {
        categorized[category] = new List<Type>();
      }
      
      categorized[category].Add(type);
    }

    _logger.LogInformation("Categorized {TypeCount} types into {CategoryCount} categories",
      allTypes.Count, categorized.Count);

    return categorized;
  }

  /// <summary>
  /// Determine category for a type
  /// </summary>
  private string DetermineCategory(Type type)
  {
    // Check for category attribute
    var categoryAttr = type.GetCustomAttribute<CategoryAttribute>();
    if (categoryAttr != null)
    {
      return categoryAttr.Category;
    }

    // Use namespace-based categorization
    var namespaceParts = (type.Namespace ?? "").Split('.');
    if (namespaceParts.Length > 1)
    {
      // Use the second-to-last namespace part as category
      return namespaceParts[^2];
    }

    // Default category
    return "Uncategorized";
  }

  /// <summary>
  /// Discover types with specific characteristics
  /// </summary>
  public List<Type> DiscoverTypesWithCharacteristics(
    Assembly[] assemblies,
    Func<Type, bool> predicate)
  {
    var types = new List<Type>();
    
    foreach (var assembly in assemblies)
    {
      try
      {
        var matchingTypes = assembly.GetTypes()
          .Where(t => t.IsClass && !t.IsAbstract && predicate(t))
          .ToList();
        
        types.AddRange(matchingTypes);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Failed to discover types with characteristics in assembly {Assembly}",
          assembly.FullName);
      }
    }
    
    return types;
  }

  /// <summary>
  /// Clear type discovery cache
  /// </summary>
  public void ClearCache()
  {
    _typeCache.Clear();
    _logger.LogDebug("Cleared type discovery cache");
  }

  /// <summary>
  /// Discover time series projection types that contain time-based data
  /// </summary>
  public List<Type> DiscoverTimeSeriesProjections(params Assembly[] assemblies)
  {
    if (!assemblies.Any())
    {
      // If no assemblies specified, scan current app domain
      assemblies = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic && 
                   !a.FullName!.StartsWith("System") &&
                   !a.FullName!.StartsWith("Microsoft"))
        .ToArray();
    }

    return DiscoverTypesWithCharacteristics(assemblies, IsTimeSeriesProjection);
  }

  /// <summary>
  /// Determine if a type is a time series projection based on naming and properties
  /// </summary>
  private bool IsTimeSeriesProjection(Type type)
  {
    // Check naming conventions for time series data
    var timeSeriesNames = new[]
    {
      "metrics", "stats", "statistics", "daily", "hourly", "monthly", "yearly",
      "timeseries", "time_series", "performance", "analytics", "summary",
      "report", "dashboard", "kpi"
    };

    var typeName = type.Name.ToLowerInvariant();
    var hasTimeSeriesName = timeSeriesNames.Any(name => typeName.Contains(name));

    if (!hasTimeSeriesName)
    {
      return false;
    }

    // Check if type has time-based properties (Date, Timestamp, etc.)
    var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
    var hasTimeProperty = properties.Any(p => 
    {
      var propertyName = p.Name.ToLowerInvariant();
      var timePropertyNames = new[] 
      { 
        "date", "timestamp", "createdat", "updatedat", "lastupdated", "lastmodified", "time" 
      };
      
      return timePropertyNames.Contains(propertyName) && IsDateTimeProperty(p);
    });

    if (!hasTimeProperty)
    {
      return false;
    }

    // Check for aggregation/metrics properties (counts, totals, averages)
    var hasMetricsProperties = properties.Any(p =>
    {
      var propertyName = p.Name.ToLowerInvariant();
      var metricsNames = new[]
      {
        "count", "total", "sum", "average", "avg", "min", "max", 
        "revenue", "amount", "quantity", "volume", "value"
      };
      
      return metricsNames.Any(metric => propertyName.Contains(metric)) &&
             IsNumericProperty(p);
    });

    return hasMetricsProperties;
  }

  /// <summary>
  /// Check if property is a numeric type suitable for metrics
  /// </summary>
  private static bool IsNumericProperty(PropertyInfo property)
  {
    var propertyType = property.PropertyType;
    var underlyingType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
    
    return underlyingType == typeof(int) || 
           underlyingType == typeof(long) ||
           underlyingType == typeof(decimal) ||
           underlyingType == typeof(double) ||
           underlyingType == typeof(float);
  }

  /// <summary>
  /// Check if property is a DateTime-based property
  /// </summary>
  private static bool IsDateTimeProperty(PropertyInfo property)
  {
    var propertyType = property.PropertyType;
    return propertyType == typeof(DateTime) || 
           propertyType == typeof(DateTime?) ||
           propertyType == typeof(DateTimeOffset) || 
           propertyType == typeof(DateTimeOffset?);
  }

  /// <summary>
  /// Get statistics about discovered types
  /// </summary>
  public TypeDiscoveryStatistics GetStatistics(params Assembly[] assemblies)
  {
    var types = DiscoverAggregateTypes(assemblies);
    var categorized = GetAggregateTypesByCategory(assemblies);
    
    return new TypeDiscoveryStatistics
    {
      TotalTypesDiscovered = types.Count,
      CategoriesFound = categorized.Count,
      TypesByCategory = categorized.ToDictionary(
        kvp => kvp.Key,
        kvp => kvp.Value.Count),
      AssembliesScanned = assemblies.Length,
      TypesByAssembly = types.GroupBy(t => t.Assembly.FullName)
        .ToDictionary(g => g.Key ?? "Unknown", g => g.Count())
    };
  }
}

/// <summary>
/// Options for type discovery
/// </summary>
public class TypeDiscoveryOptions
{
  public bool RequireAttribute { get; set; } = false;
  public bool UseNamingConvention { get; set; } = true;
  public List<string> NamingPatterns { get; set; } = new();
  public List<string> NamespacePatterns { get; set; } = new();
  public List<string> ExcludePatterns { get; set; } = new();
  public List<string> ExcludeNamespaces { get; set; } = new() { "System", "Microsoft" };
  public List<Type> BaseTypes { get; set; } = new();
  public List<Type> RequiredInterfaces { get; set; } = new();
  public Func<Type, bool>? CustomValidator { get; set; }
}

/// <summary>
/// Statistics about type discovery
/// </summary>
public class TypeDiscoveryStatistics
{
  public int TotalTypesDiscovered { get; init; }
  public int CategoriesFound { get; init; }
  public Dictionary<string, int> TypesByCategory { get; init; } = new();
  public int AssembliesScanned { get; init; }
  public Dictionary<string, int> TypesByAssembly { get; init; } = new();
}

/// <summary>
/// Attribute for marking aggregate categories
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class CategoryAttribute : Attribute
{
  public string Category { get; }
  
  public CategoryAttribute(string category)
  {
    Category = category;
  }
}