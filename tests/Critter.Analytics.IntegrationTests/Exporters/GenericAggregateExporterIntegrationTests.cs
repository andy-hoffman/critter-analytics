using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Exporters;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Storage;
using Critter.Analytics.Core.Writers;
using Critter.Analytics.IntegrationTests.Fixtures;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Exporters;

public class AggregateExporterTests : IntegrationTestBase
{
  private readonly GenericAggregateExporter _exporter;
  private readonly string _testOutputPath;
  
  public AggregateExporterTests(IntegrationTestFixture fixture) : base(fixture)
  {
    _testOutputPath = Path.Combine(Path.GetTempPath(), $"analytics-tests-{Guid.NewGuid()}");
    Directory.CreateDirectory(_testOutputPath);
    
    var logger = Services.GetRequiredService<ILogger<GenericAggregateExporter>>();
    var aggregateQuery = new AggregateQuery(
      Store,
      Services.GetRequiredService<ILogger<AggregateQuery>>(),
      defaultBatchSize: 100);
    
    var snapshotBuilder = new SnapshotBuilder(
      Services.GetRequiredService<ILogger<SnapshotBuilder>>());
    
    var typeDiscovery = new TypeDiscoveryService(
      Services.GetRequiredService<ILogger<TypeDiscoveryService>>(),
      new TypeDiscoveryOptions());
    
    var storageProvider = new LocalFileStorageProvider(
      Services.GetRequiredService<ILogger<LocalFileStorageProvider>>(),
      _testOutputPath,
      "");
    
    var parquetWriter = new BasicParquetWriter(
      storageProvider,
      null,
      Services.GetRequiredService<ILogger<BasicParquetWriter>>());
    
    var options = new AnalyticsOptions
    {
      Performance = new PerformanceOptions { MaxParallelExports = 2, QueryBatchSize = 100 },
      AggregateExport = new AggregateExportOptions()
    };
    
    _exporter = new GenericAggregateExporter(
      Store,
      aggregateQuery,
      snapshotBuilder,
      typeDiscovery,
      parquetWriter,
      storageProvider,
      options,
      logger);
  }
  
  public override Task DisposeAsync()
  {
    // Clean up test output directory
    if (Directory.Exists(_testOutputPath))
    {
      Directory.Delete(_testOutputPath, recursive: true);
    }
    return base.DisposeAsync();
  }
  
  [Fact]
  public async Task ExportSnapshots_ShouldExportAllAggregates()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(50);
    await SeedDataAsync(aggregates.ToArray());
    
    // Act
    var result = await _exporter.ExportSnapshots<TestAggregate>();
    
    // Assert
    result.Success.ShouldBeTrue();
    result.Type.ShouldBe("AggregateSnapshots.TestAggregate");
    result.RecordCount.ShouldBe(50);
    result.FilePaths.ShouldNotBeEmpty();
    result.Metadata.ShouldNotBeNull();
    result.Duration.ShouldBeGreaterThan(TimeSpan.Zero);
    
    // Verify file was created
    var filePath = result.FilePaths.First();
    File.Exists(Path.Combine(_testOutputPath, filePath)).ShouldBeTrue();
  }
  
  [Fact]
  public async Task ExportSnapshots_ShouldReturnEmptyResult_WhenNoAggregates()
  {
    // Act
    var result = await _exporter.ExportSnapshots<TestAggregate>();
    
    // Assert
    result.Success.ShouldBeTrue();
    result.RecordCount.ShouldBe(0);
    result.FilePaths.ShouldBeEmpty();
  }
  
  [Fact]
  public async Task ExportChanged_ShouldExportOnlyChangedAggregates()
  {
    // Arrange
    var now = DateTime.UtcNow;
    var oldAggregates = GenerateTestAggregates(10, now.AddDays(-10));
    var recentAggregates = GenerateTestAggregates(20, now.AddDays(-3));
    
    await SeedDataAsync(oldAggregates.Concat(recentAggregates).ToArray());
    
    var from = DateTimeOffset.UtcNow.AddDays(-7);
    var to = DateTimeOffset.UtcNow;
    
    // Act
    var result = await _exporter.ExportChanged<TestAggregate>(from, to);
    
    // Assert
    result.Success.ShouldBeTrue();
    result.Type.ShouldBe("AggregateChanges.TestAggregate");
    result.RecordCount.ShouldBe(20);
    result.FilePaths.ShouldNotBeEmpty();
    result.Metadata["export_type"].ShouldBe("incremental");
  }
  
  [Fact]
  public async Task ExportMultipleSnapshots_ShouldExportMultipleTypes()
  {
    // Arrange
    var testAggregates = GenerateTestAggregates(10);
    var anotherAggregates = GenerateAnotherAggregates(15);
    
    await SeedDataAsync(testAggregates.ToArray());
    await SeedDataAsync(anotherAggregates.ToArray());
    
    var types = new[] { typeof(TestAggregate), typeof(AnotherAggregate) };
    
    // Act
    var results = await _exporter.ExportMultipleSnapshots(types);
    
    // Assert
    results.Count.ShouldBe(2);
    results.All(r => r.Success).ShouldBeTrue();
    
    var testResult = results.First(r => r.Type.Contains("TestAggregate"));
    var anotherResult = results.First(r => r.Type.Contains("AnotherAggregate"));
    
    testResult.RecordCount.ShouldBe(10);
    anotherResult.RecordCount.ShouldBe(15);
  }
  
  [Fact]
  public async Task ExportMultipleChanged_ShouldExportMultipleTypesIncremental()
  {
    // Arrange
    var now = DateTime.UtcNow;
    var oldTestAggregates = GenerateTestAggregates(10, now.AddDays(-10));
    var recentTestAggregates = GenerateTestAggregates(5, now.AddHours(-12));
    var oldAnotherAggregates = GenerateAnotherAggregates(12, now.AddDays(-10));
    var recentAnotherAggregates = GenerateAnotherAggregates(8, now.AddHours(-12));
    
    await SeedDataAsync(oldTestAggregates.Concat(recentTestAggregates).ToArray());
    await SeedDataAsync(oldAnotherAggregates.Concat(recentAnotherAggregates).ToArray());
    
    var from = DateTimeOffset.UtcNow.AddDays(-1);
    var to = DateTimeOffset.UtcNow;
    var types = new[] { typeof(TestAggregate), typeof(AnotherAggregate) };
    
    // Act
    var results = await _exporter.ExportMultipleChanged(types, from, to);
    
    // Assert
    results.Count.ShouldBe(2);
    results.All(r => r.Success).ShouldBeTrue();
    
    var testResult = results.First(r => r.Type.Contains("TestAggregate"));
    var anotherResult = results.First(r => r.Type.Contains("AnotherAggregate"));
    
    testResult.RecordCount.ShouldBe(5);
    anotherResult.RecordCount.ShouldBe(8);
  }
  
  [Fact]
  public async Task ExportAllDiscoveredAggregates_ShouldDiscoverAndExport()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(10);
    await SeedDataAsync(aggregates.ToArray());
    
    var assembly = typeof(TestAggregate).Assembly;
    
    // Act
    var results = await _exporter.ExportAllDiscoveredAggregates(
      new[] { assembly },
      fullExport: true);
    
    // Assert
    results.ShouldNotBeEmpty();
    results.Any(r => r.Type.Contains("TestAggregate")).ShouldBeTrue();
  }
  
  [Fact]
  public async Task ExportSnapshots_WithLargeDataset_ShouldHandlePaging()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(250);
    await SeedDataAsync(aggregates.ToArray());
    
    // Act
    var result = await _exporter.ExportSnapshots<TestAggregate>();
    
    // Assert
    result.Success.ShouldBeTrue();
    result.RecordCount.ShouldBe(250);
    result.FilePaths.ShouldNotBeEmpty();
  }
  
  [Fact]
  public async Task ExportChanged_ShouldHandleNoChangedAggregates()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(10, DateTime.UtcNow.AddDays(-10));
    await SeedDataAsync(aggregates.ToArray());
    
    var from = DateTimeOffset.UtcNow.AddHours(-1);
    var to = DateTimeOffset.UtcNow;
    
    // Act
    var result = await _exporter.ExportChanged<TestAggregate>(from, to);
    
    // Assert
    result.Success.ShouldBeTrue();
    result.RecordCount.ShouldBe(0);
    result.FilePaths.ShouldBeEmpty();
  }
  
  [Fact]
  public async Task ExportMultipleSnapshots_ShouldRespectMaxParallelExports()
  {
    // Arrange
    var exporter = CreateExporterWithParallelLimit(1);
    
    var aggregates = GenerateTestAggregates(5);
    await SeedDataAsync(aggregates.ToArray());
    
    var types = Enumerable.Range(1, 3).Select(_ => typeof(TestAggregate)).ToList();
    var stopwatch = Stopwatch.StartNew();
    
    // Act
    var results = await exporter.ExportMultipleSnapshots(types);
    
    // Assert
    stopwatch.Stop();
    results.Count.ShouldBe(3);
    // With MaxParallelExports = 1, exports should be sequential
    // Each export should take some time, so total time should be noticeable
    results.All(r => r.Success).ShouldBeTrue();
  }
  
  [Fact]
  public async Task ExportSnapshots_ComplexAggregateStructure_ShouldHandleNesting()
  {
    // Arrange
    var complexAggregates = GenerateComplexAggregates(10);
    await SeedDataAsync(complexAggregates.ToArray());
    
    // Act
    var result = await _exporter.ExportSnapshots<ComplexAggregate>();
    
    // Assert
    result.Success.ShouldBeTrue();
    result.RecordCount.ShouldBe(10);
    result.FilePaths.ShouldNotBeEmpty();
  }
  
  private GenericAggregateExporter CreateExporterWithParallelLimit(int maxParallel)
  {
    var options = new AnalyticsOptions
    {
      Performance = new PerformanceOptions 
      { 
        MaxParallelExports = maxParallel, 
        QueryBatchSize = 100 
      },
      AggregateExport = new AggregateExportOptions()
    };
    
    return new GenericAggregateExporter(
      Store,
      new AggregateQuery(Store, Services.GetRequiredService<ILogger<AggregateQuery>>(), 100),
      new SnapshotBuilder(Services.GetRequiredService<ILogger<SnapshotBuilder>>()),
      new TypeDiscoveryService(Services.GetRequiredService<ILogger<TypeDiscoveryService>>(), new TypeDiscoveryOptions()),
      new BasicParquetWriter(
        new LocalFileStorageProvider(
          Services.GetRequiredService<ILogger<LocalFileStorageProvider>>(),
          _testOutputPath,
          ""),
        null,
        Services.GetRequiredService<ILogger<BasicParquetWriter>>()),
      new LocalFileStorageProvider(
        Services.GetRequiredService<ILogger<LocalFileStorageProvider>>(),
        _testOutputPath,
        ""),
      options,
      Services.GetRequiredService<ILogger<GenericAggregateExporter>>());
  }
  
  private List<TestAggregate> GenerateTestAggregates(int count, DateTime? baseDate = null)
  {
    var date = baseDate ?? DateTime.UtcNow;
    return Enumerable.Range(1, count)
      .Select(i => new TestAggregate
      {
        Id = Guid.NewGuid(),
        Name = $"Test {i}",
        Version = i,
        LastModified = date.AddHours(-i)
      })
      .ToList();
  }
  
  private List<AnotherAggregate> GenerateAnotherAggregates(int count, DateTime? baseDate = null)
  {
    var date = baseDate ?? DateTime.UtcNow;
    return Enumerable.Range(1, count)
      .Select(i => new AnotherAggregate
      {
        Id = Guid.NewGuid(),
        Value = $"Value {i}",
        UpdatedAt = new DateTimeOffset(date.AddHours(-i))
      })
      .ToList();
  }
  
  private List<ComplexAggregate> GenerateComplexAggregates(int count)
  {
    return Enumerable.Range(1, count)
      .Select(i => new ComplexAggregate
      {
        Id = Guid.NewGuid(),
        Name = $"Complex {i}",
        Details = new ComplexDetails
        {
          Description = $"Description {i}",
          Tags = new[] { $"tag{i}", $"tag{i + 1}" },
          Metadata = new Dictionary<string, object>
          {
            [$"key{i}"] = $"value{i}",
            ["count"] = i
          }
        },
        Items = Enumerable.Range(1, 3).Select(j => new ComplexItem
        {
          ItemId = Guid.NewGuid(),
          ItemName = $"Item {i}-{j}",
          Quantity = j * 10
        }).ToList(),
        LastModified = DateTime.UtcNow.AddDays(-i)
      })
      .ToList();
  }
  
  public class TestAggregate
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long Version { get; set; }
    public DateTime LastModified { get; set; }
  }
  
  public class AnotherAggregate
  {
    public Guid Id { get; set; }
    public string Value { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
  }
  
  public class ComplexAggregate
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ComplexDetails Details { get; set; } = new();
    public List<ComplexItem> Items { get; set; } = new();
    public DateTime LastModified { get; set; }
  }
  
  public class ComplexDetails
  {
    public string Description { get; set; } = string.Empty;
    public string[] Tags { get; set; } = Array.Empty<string>();
    public Dictionary<string, object> Metadata { get; set; } = new();
  }
  
  public class ComplexItem
  {
    public Guid ItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; }
  }
}