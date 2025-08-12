using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Exporters;

namespace Critter.Analytics.UnitTests.Exporters;

public class SnapshotBuilderTests
{
  private readonly ILogger<SnapshotBuilder> _logger;
  private readonly SnapshotBuilder _snapshotBuilder;

  public SnapshotBuilderTests()
  {
    _logger = Substitute.For<ILogger<SnapshotBuilder>>();
    _snapshotBuilder = new SnapshotBuilder(_logger);
  }

  [Fact]
  public void BuildSnapshot_ShouldIncludeMetadata_WhenRequested()
  {
    // Arrange
    var aggregate = new TestAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Test Aggregate",
      Version = 5,
      LastModified = DateTime.UtcNow
    };

    // Act
    var snapshot = _snapshotBuilder.BuildSnapshot(aggregate, includeMetadata: true);

    // Assert
    Assert.NotNull(snapshot);
    Assert.Equal(aggregate, snapshot.Data);
    Assert.Equal("TestAggregate", snapshot.Type);
    Assert.Equal(aggregate.Id, snapshot.Id);
    Assert.Equal(5L, snapshot.Version);
    Assert.NotNull(snapshot.LastModified);
    Assert.True(snapshot.SnapshotTimestamp > DateTimeOffset.MinValue);
  }

  [Fact]
  public void BuildSnapshot_ShouldExcludeMetadata_WhenNotRequested()
  {
    // Arrange
    var aggregate = new TestAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Test Aggregate",
      Version = 5,
      LastModified = DateTime.UtcNow
    };

    // Act
    var snapshot = _snapshotBuilder.BuildSnapshot(aggregate, includeMetadata: false);

    // Assert
    Assert.NotNull(snapshot);
    Assert.Equal(aggregate, snapshot.Data);
    Assert.Null(snapshot.Id);
    Assert.Null(snapshot.Version);
    Assert.Null(snapshot.LastModified);
  }

  [Fact]
  public void BuildSnapshots_ShouldProcessMultipleAggregates()
  {
    // Arrange
    var aggregates = new List<TestAggregate>
    {
      new() { Id = Guid.NewGuid(), Name = "Aggregate 1", Version = 1 },
      new() { Id = Guid.NewGuid(), Name = "Aggregate 2", Version = 2 },
      new() { Id = Guid.NewGuid(), Name = "Aggregate 3", Version = 3 }
    };

    // Act
    var snapshots = _snapshotBuilder.BuildSnapshots(aggregates, includeMetadata: true);

    // Assert
    Assert.Equal(3, snapshots.Count);
    Assert.All(snapshots, s => Assert.NotNull(s.Data));
    Assert.All(snapshots, s => Assert.NotNull(s.Id));
    Assert.All(snapshots, s => Assert.NotNull(s.Version));
  }

  [Fact]
  public void BuildSnapshot_ShouldFilterProperties_WhenIncludeListProvided()
  {
    // Arrange
    var aggregate = new TestAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Test",
      Description = "Description",
      Category = "Category1"
    };
    
    var includeProperties = new HashSet<string> { "Id", "Name" };

    // Act
    var snapshot = _snapshotBuilder.BuildSnapshot(
      aggregate, 
      includeMetadata: false,
      includeProperties: includeProperties);

    // Assert
    Assert.NotNull(snapshot.FilteredData);
    Assert.Equal(2, snapshot.FilteredData.Count);
    Assert.True(snapshot.FilteredData.ContainsKey("Id"));
    Assert.True(snapshot.FilteredData.ContainsKey("Name"));
    Assert.False(snapshot.FilteredData.ContainsKey("Description"));
  }

  [Fact]
  public void BuildSnapshot_ShouldFilterProperties_WhenExcludeListProvided()
  {
    // Arrange
    var aggregate = new TestAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Test",
      Description = "Description",
      Category = "Category1"
    };
    
    var excludeProperties = new HashSet<string> { "Description", "Category" };

    // Act
    var snapshot = _snapshotBuilder.BuildSnapshot(
      aggregate,
      includeMetadata: false,
      excludeProperties: excludeProperties);

    // Assert
    Assert.NotNull(snapshot.FilteredData);
    Assert.True(snapshot.FilteredData.ContainsKey("Id"));
    Assert.True(snapshot.FilteredData.ContainsKey("Name"));
    Assert.False(snapshot.FilteredData.ContainsKey("Description"));
    Assert.False(snapshot.FilteredData.ContainsKey("Category"));
  }

  [Fact]
  public void BuildFlattenedSnapshots_ShouldFlattenNestedObjects()
  {
    // Arrange
    var aggregate = new ComplexAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Complex",
      Nested = new NestedObject
      {
        Value = "NestedValue",
        Count = 42
      }
    };

    // Act
    var flattened = _snapshotBuilder.BuildFlattenedSnapshots(
      new[] { aggregate },
      includeMetadata: false,
      maxDepth: 2);

    // Assert
    Assert.Single(flattened);
    var result = flattened.First();
    Assert.True(result.ContainsKey("Name"));
    Assert.True(result.ContainsKey("Nested.Value"));
    Assert.True(result.ContainsKey("Nested.Count"));
    Assert.Equal("Complex", result["Name"]);
    Assert.Equal("NestedValue", result["Nested.Value"]);
    Assert.Equal(42, result["Nested.Count"]);
  }

  [Fact]
  public void BuildFlattenedSnapshots_ShouldHandleCollections()
  {
    // Arrange
    var aggregate = new AggregateWithCollection
    {
      Id = Guid.NewGuid(),
      Name = "Collection Test",
      Items = new List<string> { "Item1", "Item2", "Item3" }
    };

    // Act
    var flattened = _snapshotBuilder.BuildFlattenedSnapshots(
      new[] { aggregate },
      includeMetadata: false,
      maxDepth: 2);

    // Assert
    Assert.Single(flattened);
    var result = flattened.First();
    Assert.True(result.ContainsKey("Items[0]"));
    Assert.True(result.ContainsKey("Items[1]"));
    Assert.True(result.ContainsKey("Items[2]"));
    Assert.Equal("Item1", result["Items[0]"]);
    Assert.Equal("Item2", result["Items[1]"]);
    Assert.Equal("Item3", result["Items[2]"]);
  }

  [Fact]
  public void BuildFlattenedSnapshots_ShouldTruncateLargeCollections()
  {
    // Arrange
    var aggregate = new AggregateWithCollection
    {
      Id = Guid.NewGuid(),
      Name = "Large Collection",
      Items = Enumerable.Range(1, 150).Select(i => $"Item{i}").ToList()
    };

    // Act
    var flattened = _snapshotBuilder.BuildFlattenedSnapshots(
      new[] { aggregate },
      includeMetadata: false,
      maxDepth: 2);

    // Assert
    Assert.Single(flattened);
    var result = flattened.First();
    Assert.True(result.ContainsKey("Items[99]"));
    Assert.False(result.ContainsKey("Items[100]"));
    Assert.True(result.ContainsKey("Items_truncated"));
    Assert.Equal(true, result["Items_truncated"]);
  }

  [Fact]
  public void BuildFlattenedSnapshots_ShouldRespectMaxDepth()
  {
    // Arrange
    var aggregate = new DeeplyNestedAggregate
    {
      Id = Guid.NewGuid(),
      Level1 = new Level1Object
      {
        Value = "L1",
        Level2 = new Level2Object
        {
          Value = "L2",
          Level3 = new Level3Object
          {
            Value = "L3"
          }
        }
      }
    };

    // Act
    var flattened = _snapshotBuilder.BuildFlattenedSnapshots(
      new[] { aggregate },
      includeMetadata: false,
      maxDepth: 2);

    // Assert
    Assert.Single(flattened);
    var result = flattened.First();
    Assert.True(result.ContainsKey("Level1.Value"));
    Assert.Equal("L1", result["Level1.Value"]);
    Assert.True(result.ContainsKey("Level1.Level2"));
    Assert.Equal("[Level2Object]", result["Level1.Level2"]);
  }

  [Fact]
  public void BuildFlattenedSnapshots_ShouldAddMetadata_WhenRequested()
  {
    // Arrange
    var aggregate = new TestAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Test",
      Version = 10,
      LastModified = DateTime.UtcNow
    };

    // Act
    var flattened = _snapshotBuilder.BuildFlattenedSnapshots(
      new[] { aggregate },
      includeMetadata: true,
      maxDepth: 1);

    // Assert
    Assert.Single(flattened);
    var result = flattened.First();
    Assert.True(result.ContainsKey("__type"));
    Assert.True(result.ContainsKey("__fullType"));
    Assert.True(result.ContainsKey("__snapshotTimestamp"));
    Assert.True(result.ContainsKey("__id"));
    Assert.True(result.ContainsKey("__version"));
    Assert.True(result.ContainsKey("__lastModified"));
    Assert.Equal("TestAggregate", result["__type"]);
    Assert.Equal(aggregate.Id, result["__id"]);
    Assert.Equal(10L, result["__version"]);
  }

  [Fact]
  public void BuildSnapshot_ShouldHandleNullProperties()
  {
    // Arrange
    var aggregate = new TestAggregate
    {
      Id = Guid.NewGuid(),
      Name = null!,
      Description = null
    };

    // Act
    var snapshot = _snapshotBuilder.BuildSnapshot(aggregate, includeMetadata: true);

    // Assert
    Assert.NotNull(snapshot);
    Assert.Equal(aggregate, snapshot.Data);
    Assert.Null(snapshot.Data.Name);
    Assert.Null(snapshot.Data.Description);
  }

  [Fact]
  public void BuildSnapshot_ShouldExtractTypeHierarchy()
  {
    // Arrange
    var aggregate = new DerivedAggregate
    {
      Id = Guid.NewGuid(),
      Name = "Derived",
      DerivedProperty = "Extra"
    };

    // Act
    var snapshot = _snapshotBuilder.BuildSnapshot(aggregate, includeMetadata: true);

    // Assert
    Assert.NotNull(snapshot.TypeHierarchy);
    Assert.Contains("DerivedAggregate", snapshot.TypeHierarchy);
    Assert.Contains("TestAggregate", snapshot.TypeHierarchy);
  }

  [Fact]
  public void ClearCache_ShouldNotThrow()
  {
    // Act & Assert
    _snapshotBuilder.ClearCache();
    // Just verify it doesn't throw
    Assert.True(true);
  }

  private class TestAggregate
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Category { get; set; } = string.Empty;
    public long Version { get; set; }
    public DateTime LastModified { get; set; }
  }

  private class DerivedAggregate : TestAggregate
  {
    public string DerivedProperty { get; set; } = string.Empty;
  }

  private class ComplexAggregate
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public NestedObject? Nested { get; set; }
  }

  private class NestedObject
  {
    public string Value { get; set; } = string.Empty;
    public int Count { get; set; }
  }

  private class AggregateWithCollection
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> Items { get; set; } = new();
  }

  private class DeeplyNestedAggregate
  {
    public Guid Id { get; set; }
    public Level1Object? Level1 { get; set; }
  }

  private class Level1Object
  {
    public string Value { get; set; } = string.Empty;
    public Level2Object? Level2 { get; set; }
  }

  private class Level2Object
  {
    public string Value { get; set; } = string.Empty;
    public Level3Object? Level3 { get; set; }
  }

  private class Level3Object
  {
    public string Value { get; set; } = string.Empty;
  }
}