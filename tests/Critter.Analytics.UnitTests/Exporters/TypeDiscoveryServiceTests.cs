using System.Reflection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Exporters;

namespace Critter.Analytics.UnitTests.Exporters;

public class TypeDiscoveryServiceTests
{
  private readonly ILogger<TypeDiscoveryService> _logger;
  private readonly TypeDiscoveryService _typeDiscoveryService;

  public TypeDiscoveryServiceTests()
  {
    _logger = Substitute.For<ILogger<TypeDiscoveryService>>();
    _typeDiscoveryService = new TypeDiscoveryService(_logger);
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldFindTypesMatchingNamingConvention()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = true,
      NamingPatterns = new List<string> { ".*Aggregate$", ".*Entity$" }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    Assert.NotEmpty(types);
    Assert.All(types, t => 
      Assert.True(t.Name.EndsWith("Aggregate") || t.Name.EndsWith("Entity")));
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldExcludeAbstractClasses()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = true,
      NamingPatterns = new List<string> { ".*TestType$" }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    Assert.DoesNotContain(types, t => t.IsAbstract);
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldRespectNamespacePatterns()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = false,
      NamespacePatterns = new List<string> { ".*\\.Exporters$" }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    if (types.Any())
    {
      Assert.All(types, t => Assert.EndsWith(".Exporters", t.Namespace));
    }
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldExcludeByPattern()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = false,
      ExcludePatterns = new List<string> { ".*Test.*" }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    Assert.DoesNotContain(types, t => t.Name.Contains("Test"));
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldCacheResults()
  {
    // Arrange
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types1 = _typeDiscoveryService.DiscoverAggregateTypes(assembly);
    var types2 = _typeDiscoveryService.DiscoverAggregateTypes(assembly);

    // Assert
    Assert.Same(types1, types2); // Should return the same cached instance
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldRequireAttribute_WhenConfigured()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      RequireAttribute = true
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    // Should only find types with appropriate attributes
    Assert.All(types, t =>
    {
      var hasAttribute = t.GetCustomAttributes(true)
        .Any(attr => attr.GetType().Name.Contains("Aggregate") || 
                    attr.GetType().Name.Contains("Exportable"));
      Assert.True(hasAttribute || !types.Contains(t));
    });
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldCheckBaseTypes()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = false,
      BaseTypes = new List<Type> { typeof(BaseAggregate) }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    if (types.Any())
    {
      Assert.All(types, t => Assert.True(typeof(BaseAggregate).IsAssignableFrom(t)));
    }
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldCheckInterfaces()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = false,
      RequiredInterfaces = new List<Type> { typeof(IAggregate) }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    if (types.Any())
    {
      Assert.All(types, t => Assert.True(typeof(IAggregate).IsAssignableFrom(t)));
    }
  }

  [Fact]
  public void GetAggregateTypesByCategory_ShouldCategorizeTypes()
  {
    // Arrange
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var categorized = _typeDiscoveryService.GetAggregateTypesByCategory(assembly);

    // Assert
    Assert.NotNull(categorized);
    foreach (var category in categorized)
    {
      Assert.NotEmpty(category.Key);
      Assert.NotEmpty(category.Value);
    }
  }

  [Fact]
  public void DiscoverTypesWithCharacteristics_ShouldApplyCustomPredicate()
  {
    // Arrange
    var assembly = Assembly.GetExecutingAssembly();
    Func<Type, bool> predicate = t => t.GetProperties().Length > 3;

    // Act
    var types = _typeDiscoveryService.DiscoverTypesWithCharacteristics(
      new[] { assembly },
      predicate);

    // Assert
    if (types.Any())
    {
      Assert.All(types, t => Assert.True(t.GetProperties().Length > 3));
    }
  }

  [Fact]
  public void GetStatistics_ShouldReturnCorrectStatistics()
  {
    // Arrange
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var stats = _typeDiscoveryService.GetStatistics(assembly);

    // Assert
    Assert.NotNull(stats);
    Assert.Equal(1, stats.AssembliesScanned);
    Assert.True(stats.TotalTypesDiscovered >= 0);
    Assert.True(stats.CategoriesFound >= 0);
    Assert.NotNull(stats.TypesByCategory);
    Assert.NotNull(stats.TypesByAssembly);
  }

  [Fact]
  public void ClearCache_ShouldClearDiscoveryCache()
  {
    // Arrange
    var assembly = Assembly.GetExecutingAssembly();
    var types1 = _typeDiscoveryService.DiscoverAggregateTypes(assembly);

    // Act
    _typeDiscoveryService.ClearCache();
    var types2 = _typeDiscoveryService.DiscoverAggregateTypes(assembly);

    // Assert
    Assert.NotSame(types1, types2); // Should be different instances after cache clear
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldHandleCustomValidator()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = false,
      CustomValidator = t => t.GetProperties().Any(p => p.Name == "Id")
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    if (types.Any())
    {
      Assert.All(types, t => 
        Assert.Contains(t.GetProperties(), p => p.Name == "Id"));
    }
  }

  [Fact]
  public void DiscoverAggregateTypes_ShouldHandleExcludeNamespaces()
  {
    // Arrange
    var options = new TypeDiscoveryOptions
    {
      UseNamingConvention = false,
      ExcludeNamespaces = new List<string> { "System", "Microsoft", "NSubstitute" }
    };
    var service = new TypeDiscoveryService(_logger, options);
    var assembly = Assembly.GetExecutingAssembly();

    // Act
    var types = service.DiscoverAggregateTypes(assembly);

    // Assert
    Assert.DoesNotContain(types, t => 
      t.Namespace?.StartsWith("System") == true ||
      t.Namespace?.StartsWith("Microsoft") == true ||
      t.Namespace?.StartsWith("NSubstitute") == true);
  }
}

// Test types for discovery
public class TestAggregate
{
  public Guid Id { get; set; }
  public string Name { get; set; } = string.Empty;
}

public class TestEntity
{
  public Guid Id { get; set; }
  public string Value { get; set; } = string.Empty;
}

public abstract class AbstractAggregate
{
  public Guid Id { get; set; }
}

public class ConcreteAggregate : AbstractAggregate
{
  public string Data { get; set; } = string.Empty;
}

public interface IAggregate
{
  Guid Id { get; }
}

public class BaseAggregate
{
  public Guid Id { get; set; }
  public long Version { get; set; }
}

public class DerivedAggregate : BaseAggregate, IAggregate
{
  public string Name { get; set; } = string.Empty;
}

[Category("Orders")]
public class OrderAggregate
{
  public Guid Id { get; set; }
  public decimal Total { get; set; }
}

[AttributeUsage(AttributeTargets.Class)]
public class AggregateAttribute : Attribute { }

[Aggregate]
public class AttributedAggregate
{
  public Guid Id { get; set; }
}