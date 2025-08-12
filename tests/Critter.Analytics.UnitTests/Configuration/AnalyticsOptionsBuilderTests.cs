using System;
using System.Linq;
using Xunit;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Configuration
{
  public class AnalyticsOptionsBuilderTests
  {
    private class TestAggregate { }
    private class TestProjection { }
    
    [Fact]
    public void Build_WithDefaultOptions_ReturnsValidOptions()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder.Build();
      
      Assert.NotNull(options);
      Assert.NotNull(options.Storage);
      Assert.NotNull(options.RealTimeExport);
      Assert.NotNull(options.Performance);
      Assert.Empty(options.Schedules);
      Assert.Empty(options.AggregateTypes);
      Assert.Empty(options.TimeSeriesProjections);
      Assert.False(options.EnableRealTimeExport);
      Assert.True(options.AutoDiscoverTypes);
    }
    
    [Fact]
    public void WithStorage_ConfiguresStorageOptions()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .WithStorage(storage => storage.UseS3("test-bucket", "us-west-2"))
        .Build();
      
      Assert.Equal(StorageProvider.S3, options.Storage.Provider);
      Assert.Equal("test-bucket", options.Storage.S3.BucketName);
      Assert.Equal("us-west-2", options.Storage.S3.Region);
    }
    
    [Fact]
    public void AddSchedule_WithValidConfiguration_AddsSchedule()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .AddSchedule("test-schedule", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromHours(1)))
        .Build();
      
      Assert.Single(options.Schedules);
      Assert.Equal("test-schedule", options.Schedules[0].Name);
      Assert.Equal(ExportType.Incremental, options.Schedules[0].Type);
      Assert.Equal(TimeSpan.FromHours(1), options.Schedules[0].Interval);
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void AddSchedule_WithInvalidName_ThrowsException(string name)
    {
      var builder = new AnalyticsOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() =>
        builder.AddSchedule(name, schedule => schedule.Every(TimeSpan.FromHours(1))));
    }
    
    [Fact]
    public void IncludeAggregates_SingleGeneric_AddsType()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .IncludeAggregates<TestAggregate>()
        .Build();
      
      Assert.Single(options.AggregateTypes);
      Assert.Equal(typeof(TestAggregate), options.AggregateTypes[0]);
    }
    
    [Fact]
    public void IncludeAggregates_MultipleGenerics_AddsTypes()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .IncludeAggregates<TestAggregate, TestProjection>()
        .Build();
      
      Assert.Equal(2, options.AggregateTypes.Count);
      Assert.Contains(typeof(TestAggregate), options.AggregateTypes);
      Assert.Contains(typeof(TestProjection), options.AggregateTypes);
    }
    
    [Fact]
    public void IncludeAggregates_WithTypeArray_AddsTypes()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .IncludeAggregates(typeof(TestAggregate), typeof(TestProjection))
        .Build();
      
      Assert.Equal(2, options.AggregateTypes.Count);
      Assert.Contains(typeof(TestAggregate), options.AggregateTypes);
      Assert.Contains(typeof(TestProjection), options.AggregateTypes);
    }
    
    [Fact]
    public void IncludeAggregates_WithNullArray_ThrowsException()
    {
      var builder = new AnalyticsOptionsBuilder();
      
      Assert.Throws<ArgumentNullException>(() => builder.IncludeAggregates((Type[])null));
    }
    
    [Fact]
    public void IncludeAggregates_WithNullType_ThrowsException()
    {
      var builder = new AnalyticsOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.IncludeAggregates(typeof(TestAggregate), null));
    }
    
    [Fact]
    public void IncludeAggregates_WithNonClassType_ThrowsException()
    {
      var builder = new AnalyticsOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.IncludeAggregates(typeof(int)));
    }
    
    [Fact]
    public void AddTimeSeriesProjection_Generic_AddsType()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .AddTimeSeriesProjection<TestProjection>()
        .Build();
      
      Assert.Single(options.TimeSeriesProjections);
      Assert.Equal(typeof(TestProjection), options.TimeSeriesProjections[0]);
    }
    
    [Fact]
    public void AddTimeSeriesProjection_WithType_AddsType()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .AddTimeSeriesProjection(typeof(TestProjection))
        .Build();
      
      Assert.Single(options.TimeSeriesProjections);
      Assert.Equal(typeof(TestProjection), options.TimeSeriesProjections[0]);
    }
    
    [Fact]
    public void AddTimeSeriesProjection_WithNullType_ThrowsException()
    {
      var builder = new AnalyticsOptionsBuilder();
      
      Assert.Throws<ArgumentNullException>(() => builder.AddTimeSeriesProjection((Type)null));
    }
    
    [Fact]
    public void AddTimeSeriesProjection_WithNonClassType_ThrowsException()
    {
      var builder = new AnalyticsOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.AddTimeSeriesProjection(typeof(int)));
    }
    
    [Fact]
    public void EnableRealTimeExport_WithoutConfiguration_EnablesWithDefaults()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .EnableRealTimeExport()
        .Build();
      
      Assert.True(options.EnableRealTimeExport);
      Assert.Equal(10_000, options.RealTimeExport.BufferSize);
    }
    
    [Fact]
    public void EnableRealTimeExport_WithConfiguration_AppliesConfiguration()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .EnableRealTimeExport(rt => rt.BufferSize = 20_000)
        .Build();
      
      Assert.True(options.EnableRealTimeExport);
      Assert.Equal(20_000, options.RealTimeExport.BufferSize);
    }
    
    [Fact]
    public void DisableAutoDiscoverTypes_SetsFlag()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .DisableAutoDiscoverTypes()
        .Build();
      
      Assert.False(options.AutoDiscoverTypes);
    }
    
    [Fact]
    public void WithPerformance_ConfiguresPerformanceOptions()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .WithPerformance(perf => perf
          .WithMaxParallelExports(5)
          .DisableCircuitBreaker())
        .Build();
      
      Assert.Equal(5, options.Performance.MaxParallelExports);
      Assert.False(options.Performance.EnableCircuitBreaker);
    }
    
    [Fact]
    public void FluentChaining_WorksCorrectly()
    {
      var builder = new AnalyticsOptionsBuilder();
      var options = builder
        .WithStorage(storage => storage.UseLocalFileSystem("/tmp/exports"))
        .AddSchedule("hourly", schedule => schedule
          .AsIncremental()
          .Every(TimeSpan.FromHours(1))
          .WithLookback(TimeSpan.FromMinutes(30)))
        .IncludeAggregates<TestAggregate>()
        .EnableRealTimeExport(rt => rt.BatchSize = 500)
        .DisableAutoDiscoverTypes()
        .Build();
      
      Assert.Equal(StorageProvider.LocalFileSystem, options.Storage.Provider);
      Assert.Equal("/tmp/exports", options.Storage.BasePath);
      Assert.Single(options.Schedules);
      Assert.Equal("hourly", options.Schedules[0].Name);
      Assert.Single(options.AggregateTypes);
      Assert.True(options.EnableRealTimeExport);
      Assert.Equal(500, options.RealTimeExport.BatchSize);
      Assert.False(options.AutoDiscoverTypes);
    }
  }
  
  public class PerformanceOptionsBuilderTests
  {
    [Fact]
    public void WithMaxParallelExports_SetsValue()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .WithMaxParallelExports(10)
        .Build();
      
      Assert.Equal(10, options.MaxParallelExports);
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WithMaxParallelExports_InvalidValue_ThrowsException(int value)
    {
      var builder = new PerformanceOptionsBuilder();
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithMaxParallelExports(value));
    }
    
    [Fact]
    public void WithQueryBatchSize_SetsValue()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .WithQueryBatchSize(5000)
        .Build();
      
      Assert.Equal(5000, options.QueryBatchSize);
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WithQueryBatchSize_InvalidValue_ThrowsException(int value)
    {
      var builder = new PerformanceOptionsBuilder();
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithQueryBatchSize(value));
    }
    
    [Fact]
    public void EnableCircuitBreaker_EnablesFeature()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .EnableCircuitBreaker()
        .Build();
      
      Assert.True(options.EnableCircuitBreaker);
    }
    
    [Fact]
    public void EnableCircuitBreaker_WithConfiguration_AppliesConfiguration()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .EnableCircuitBreaker(cb => cb.FailureThreshold = 10)
        .Build();
      
      Assert.True(options.EnableCircuitBreaker);
      Assert.Equal(10, options.CircuitBreaker.FailureThreshold);
    }
    
    [Fact]
    public void DisableCircuitBreaker_DisablesFeature()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .DisableCircuitBreaker()
        .Build();
      
      Assert.False(options.EnableCircuitBreaker);
    }
    
    [Fact]
    public void EnableBackpressure_EnablesFeature()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .EnableBackpressure()
        .Build();
      
      Assert.True(options.EnableBackpressure);
    }
    
    [Fact]
    public void DisableBackpressure_DisablesFeature()
    {
      var builder = new PerformanceOptionsBuilder();
      var options = builder
        .DisableBackpressure()
        .Build();
      
      Assert.False(options.EnableBackpressure);
    }
  }
}