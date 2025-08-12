using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Marten;
using Marten.Schema;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Critter.Analytics.Core.Exporters;
using Critter.Analytics.IntegrationTests.Fixtures;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Exporters;

public class AggregateQueryIntegrationTests : IntegrationTestBase
{
  private readonly AggregateQuery _aggregateQuery;
  
  public AggregateQueryIntegrationTests(IntegrationTestFixture fixture) : base(fixture)
  {
    var logger = Services.GetRequiredService<ILogger<AggregateQuery>>();
    _aggregateQuery = new AggregateQuery(Store, logger, defaultBatchSize: 100);
  }
  
  [Fact]
  public async Task QueryAllAsync_ShouldReturnAllAggregates_WithPaging()
  {
    // Arrange
    var testAggregates = GenerateTestAggregates(250);
    await SeedDataAsync(testAggregates.ToArray());
    
    // Act
    var result = await _aggregateQuery.QueryAllAsync<TestAggregate>(batchSize: 100);
    
    // Assert
    result.Count.ShouldBe(250);
    result.Select(x => x.Id).Distinct().Count().ShouldBe(250);
  }
  
  [Fact]
  public async Task QueryChangedAsync_ShouldFilterByTimestamp()
  {
    // Arrange
    var now = DateTime.UtcNow;
    var oldAggregates = GenerateTestAggregates(30, now.AddDays(-10));
    var recentAggregates = GenerateTestAggregates(50, now.AddDays(-3));
    var futureAggregates = GenerateTestAggregates(20, now.AddDays(1));
    
    await SeedDataAsync(oldAggregates.Concat(recentAggregates).Concat(futureAggregates).ToArray());
    
    var from = DateTimeOffset.UtcNow.AddDays(-7);
    var to = DateTimeOffset.UtcNow;
    
    // Act
    var result = await _aggregateQuery.QueryChangedAsync<TestAggregate>(
      from, to, nameof(TestAggregate.LastModified), batchSize: 100);
    
    // Assert
    result.Count.ShouldBe(50);
    result.All(x => x.LastModified >= from && x.LastModified <= to).ShouldBeTrue();
  }
  
  [Fact]
  public async Task QueryWithFilterAsync_ShouldApplyCustomFilter()
  {
    // Arrange
    var activeAggregates = GenerateTestAggregates(25).Select(x => { x.IsActive = true; return x; }).ToList();
    var inactiveAggregates = GenerateTestAggregates(15).Select(x => { x.IsActive = false; return x; }).ToList();
    
    await SeedDataAsync(activeAggregates.Concat(inactiveAggregates).ToArray());
    
    Expression<Func<TestAggregate, bool>> filter = x => x.IsActive;
    
    // Act
    var result = await _aggregateQuery.QueryWithFilterAsync(filter, batchSize: 100);
    
    // Assert
    result.Count.ShouldBe(25);
    result.All(x => x.IsActive).ShouldBeTrue();
  }
  
  [Fact]
  public async Task QueryWithProjectionAsync_ShouldReturnProjectedData()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(30);
    await SeedDataAsync(aggregates.ToArray());
    
    Expression<Func<TestAggregate, TestProjection>> projection = 
      x => new TestProjection { Id = x.Id, Name = x.Name };
    
    // Act
    var result = await _aggregateQuery.QueryWithProjectionAsync(projection, batchSize: 100);
    
    // Assert
    result.Count.ShouldBe(30);
    result.All(r => r is TestProjection).ShouldBeTrue();
    var projections = result.Cast<TestProjection>().ToList();
    projections.Select(p => p.Id).Distinct().Count().ShouldBe(30);
  }
  
  [Fact]
  public async Task QueryByIdsAsync_ShouldBatchLargeIdSets()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(2500);
    await SeedDataAsync(aggregates.ToArray());
    var ids = aggregates.Select(a => a.Id).ToList();
    
    // Act
    var result = await _aggregateQuery.QueryByIdsAsync<TestAggregate>(ids);
    
    // Assert
    result.Count.ShouldBe(2500);
    result.Select(x => x.Id).Distinct().Count().ShouldBe(2500);
    result.Select(x => x.Id).OrderBy(x => x).ShouldBe(ids.OrderBy(x => x));
  }
  
  [Fact]
  public async Task QueryByIdsAsync_ShouldHandleNonExistentIds()
  {
    // Arrange
    var existingAggregates = GenerateTestAggregates(10);
    await SeedDataAsync(existingAggregates.ToArray());
    
    var existingIds = existingAggregates.Select(a => a.Id).ToList();
    var nonExistentIds = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
    var allIds = existingIds.Concat(nonExistentIds).ToList();
    
    // Act
    var result = await _aggregateQuery.QueryByIdsAsync<TestAggregate>(allIds);
    
    // Assert
    result.Count.ShouldBe(10);
    result.Select(x => x.Id).ShouldBe(existingIds, ignoreOrder: true);
  }
  
  [Fact]
  public async Task CountAsync_ShouldReturnCorrectCount()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(42);
    await SeedDataAsync(aggregates.ToArray());
    
    // Act
    var result = await _aggregateQuery.CountAsync<TestAggregate>();
    
    // Assert
    result.ShouldBe(42);
  }
  
  [Fact]
  public async Task CountAsync_WithFilter_ShouldApplyFilter()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(30);
    var activeCount = 0;
    foreach (var agg in aggregates)
    {
      agg.IsActive = (activeCount++ < 15);
    }
    await SeedDataAsync(aggregates.ToArray());
    
    Expression<Func<TestAggregate, bool>> filter = x => x.IsActive;
    
    // Act
    var result = await _aggregateQuery.CountAsync(filter);
    
    // Assert
    result.ShouldBe(15);
  }
  
  [Fact]
  public async Task QueryDistinctAsync_ShouldReturnDistinctValues()
  {
    // Arrange
    var aggregates = new List<TestAggregate>();
    for (int i = 0; i < 30; i++)
    {
      aggregates.Add(new TestAggregate
      {
        Id = Guid.NewGuid(),
        Name = $"Test {i}",
        Category = $"Category{(i % 3) + 1}",
        IsActive = true,
        LastModified = DateTime.UtcNow
      });
    }
    await SeedDataAsync(aggregates.ToArray());
    
    Expression<Func<TestAggregate, string>> selector = x => x.Category;
    
    // Act
    var result = await _aggregateQuery.QueryDistinctAsync(selector);
    
    // Assert
    result.Count.ShouldBe(3);
    result.OrderBy(x => x).ShouldBe(new[] { "Category1", "Category2", "Category3" });
  }
  
  [Fact]
  public async Task QueryAllAsync_ShouldHandleEmptyResults()
  {
    // Act
    var result = await _aggregateQuery.QueryAllAsync<TestAggregate>(batchSize: 100);
    
    // Assert
    result.ShouldBeEmpty();
  }
  
  [Fact]
  public async Task QueryAllAsync_ShouldHandleCancellation()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(1000);
    await SeedDataAsync(aggregates.ToArray());
    
    var cts = new CancellationTokenSource();
    cts.Cancel();
    
    // Act
    var result = await _aggregateQuery.QueryAllAsync<TestAggregate>(
      batchSize: 100,
      cancellationToken: cts.Token);
    
    // Assert
    result.ShouldBeEmpty();
  }
  
  [Fact]
  public async Task QueryWithFilterAsync_ComplexFilter_ShouldWork()
  {
    // Arrange
    var aggregates = GenerateTestAggregates(100);
    await SeedDataAsync(aggregates.ToArray());
    
    Expression<Func<TestAggregate, bool>> complexFilter = 
      x => x.Name.StartsWith("Test") && x.Version > 50 && x.IsActive;
    
    // Act
    var result = await _aggregateQuery.QueryWithFilterAsync(complexFilter, batchSize: 100);
    
    // Assert
    result.All(x => x.Name.StartsWith("Test") && x.Version > 50 && x.IsActive).ShouldBeTrue();
  }
  
  [Fact]
  public void ClearCompiledQueryCache_ShouldNotThrow()
  {
    // Act & Assert
    Should.NotThrow(() => _aggregateQuery.ClearCompiledQueryCache());
  }
  
  private List<TestAggregate> GenerateTestAggregates(int count, DateTime? baseDate = null)
  {
    var date = baseDate ?? DateTime.UtcNow;
    return Enumerable.Range(1, count)
      .Select(i => new TestAggregate
      {
        Id = Guid.NewGuid(),
        Name = $"Test {i}",
        Category = $"Category{(i % 3) + 1}",
        IsActive = i % 2 == 0,
        LastModified = date.AddHours(-i),
        Version = i
      })
      .ToList();
  }
  
  public class TestAggregate
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime LastModified { get; set; }
    public long Version { get; set; }
  }
  
  public class TestProjection
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
  }
}