using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Marten.Interceptors;

namespace Critter.Analytics.UnitTests.Marten.Interceptors;

public class EventFilterServiceTests
{
  private readonly ILogger<EventFilterService> _logger;
  private readonly IOptionsMonitor<AnalyticsOptions> _optionsMonitor;
  private readonly EventFilterService _filterService;
  private AnalyticsOptions _currentOptions;

  public EventFilterServiceTests()
  {
    _logger = Substitute.For<ILogger<EventFilterService>>();
    _optionsMonitor = Substitute.For<IOptionsMonitor<AnalyticsOptions>>();
    _currentOptions = new AnalyticsOptions
    {
      EventFilter = new EventFilterConfiguration()
    };
    _optionsMonitor.CurrentValue.Returns(_currentOptions);
    
    _filterService = new EventFilterService(_logger, _optionsMonitor);
  }

  [Fact]
  public void ShouldInclude_WithNoFilters_ReturnsTrue()
  {
    // Arrange
    var eventType = "MyApp.Events.UserCreated";

    // Act
    var result = _filterService.ShouldIncludeEvent(eventType);

    // Assert
    Assert.True(result);
  }

  [Fact]
  public void ShouldInclude_WithNullEventType_ReturnsFalse()
  {
    // Act
    var result = _filterService.ShouldIncludeEvent(null);

    // Assert
    Assert.False(result);
  }

  [Fact]
  public void ShouldInclude_WithEmptyEventType_ReturnsFalse()
  {
    // Act
    var result = _filterService.ShouldIncludeEvent("");

    // Assert
    Assert.False(result);
  }

  [Fact]
  public void ShouldInclude_WithExactMatch_InIncludeList_ReturnsTrue()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("MyApp.Events.UserCreated");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act
    var result = _filterService.ShouldIncludeEvent("MyApp.Events.UserCreated");

    // Assert
    Assert.True(result);
  }

  [Fact]
  public void ShouldInclude_WithExactMatch_InExcludeList_ReturnsFalse()
  {
    // Arrange
    _currentOptions.EventFilter.ExcludeEventTypes.Add("MyApp.Events.UserDeleted");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act
    var result = _filterService.ShouldIncludeEvent("MyApp.Events.UserDeleted");

    // Assert
    Assert.False(result);
  }

  [Fact]
  public void ShouldInclude_WithWildcardPattern_MatchesCorrectly()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("MyApp.Events.*");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserUpdated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Commands.CreateUser"));
    Assert.False(_filterService.ShouldIncludeEvent("OtherApp.Events.UserCreated"));
  }

  [Fact]
  public void ShouldInclude_WithMultipleWildcards_MatchesCorrectly()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("*.Events.*Created");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.True(_filterService.ShouldIncludeEvent("OtherApp.Events.OrderCreated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Events.UserUpdated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Commands.UserCreated"));
  }

  [Fact]
  public void ShouldInclude_WithQuestionMarkWildcard_MatchesSingleCharacter()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("MyApp.Events.User?reated");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserBreated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Events.UserXXreated"));
  }

  [Fact]
  public void ShouldInclude_ExclusionTakesPrecedence_OverInclusion()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("MyApp.Events.*");
    _currentOptions.EventFilter.ExcludeEventTypes.Add("MyApp.Events.UserDeleted");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Events.UserDeleted"));
  }

  [Fact]
  public void UpdateConfiguration_ClearsCache()
  {
    // Arrange
    var eventType = "MyApp.Events.UserCreated";
    
    // First check - should be included
    var result1 = _filterService.ShouldIncludeEvent(eventType);
    Assert.True(result1);

    // Update configuration to exclude
    _currentOptions.EventFilter.ExcludeEventTypes.Add(eventType);
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act - check again after configuration update
    var result2 = _filterService.ShouldIncludeEvent(eventType);

    // Assert
    Assert.False(result2);
  }

  [Fact]
  public void GetStats_ReturnsCorrectMetrics()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("*.Events.*");
    _currentOptions.EventFilter.ExcludeEventTypes.Add("*.Internal.*");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Process some events to populate cache
    _filterService.ShouldIncludeEvent("MyApp.Events.UserCreated");
    _filterService.ShouldIncludeEvent("MyApp.Events.UserUpdated");
    _filterService.ShouldIncludeEvent("MyApp.Internal.SystemEvent");

    // Act
    var stats = _filterService.GetStats();

    // Assert
    Assert.Equal(3, stats.CachedTypeCount);
    Assert.Equal(2, stats.CompiledRegexCount); // One for include, one for exclude
    Assert.Equal(1, stats.IncludedPatternCount);
    Assert.Equal(1, stats.ExcludedPatternCount);
  }

  [Fact]
  public void ShouldInclude_WithCaseInsensitiveMatching_Works()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("myapp.events.usercreated");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.True(_filterService.ShouldIncludeEvent("MYAPP.EVENTS.USERCREATED"));
    Assert.True(_filterService.ShouldIncludeEvent("myapp.events.usercreated"));
  }

  [Fact]
  public void ShouldInclude_CachesResults_ForPerformance()
  {
    // Arrange
    var eventType = "MyApp.Events.UserCreated";
    
    // Act - Call multiple times
    for (int i = 0; i < 100; i++)
    {
      var result = _filterService.ShouldIncludeEvent(eventType);
      Assert.True(result);
    }

    // Assert - Check cache was used (only one pattern compilation)
    var stats = _filterService.GetStats();
    Assert.Equal(1, stats.CachedTypeCount);
  }

  [Fact]
  public void ShouldInclude_WithOnlyExcludePatterns_IncludesNonMatchingEvents()
  {
    // Arrange
    _currentOptions.EventFilter.ExcludeEventTypes.Add("*.Internal.*");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Internal.SystemEvent"));
  }

  [Fact]
  public void ShouldInclude_WithInvalidRegexPattern_TreatsAsLiteral()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("[Invalid(Regex");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("[Invalid(Regex"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
  }

  [Fact]
  public async Task ShouldInclude_ThreadSafe_WithConcurrentAccess()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("*.Events.*");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    var eventTypes = new[]
    {
      "MyApp.Events.UserCreated",
      "MyApp.Events.UserUpdated",
      "MyApp.Commands.CreateUser",
      "OtherApp.Events.OrderCreated"
    };

    // Act - Concurrent access with controlled concurrency
    using var semaphore = new SemaphoreSlim(Environment.ProcessorCount);
    var tasks = new List<Task<bool>>();
    
    for (int i = 0; i < 100; i++)
    {
      foreach (var eventType in eventTypes)
      {
        tasks.Add(CheckEventInclusionAsync(eventType, semaphore));
      }
    }

    var results = await Task.WhenAll(tasks);

    // Assert - Verify consistency
    var grouped = results.Select((result, index) => new { result, eventType = eventTypes[index % eventTypes.Length] })
      .GroupBy(x => x.eventType);

    foreach (var group in grouped)
    {
      var distinctResults = group.Select(x => x.result).Distinct().ToList();
      Assert.Single(distinctResults); // All results for same event type should be the same
    }
  }

  [Fact]
  public void ShouldInclude_WithComplexPatterns_PerformsCorrectly()
  {
    // Arrange
    _currentOptions.EventFilter.IncludeEventTypes.Add("MyApp.*.User*");
    _currentOptions.EventFilter.IncludeEventTypes.Add("*.Orders.*Created");
    _currentOptions.EventFilter.ExcludeEventTypes.Add("*.Test.*");
    _currentOptions.EventFilter.ExcludeEventTypes.Add("*Debug*");
    _filterService.UpdateConfiguration(_currentOptions.EventFilter!);

    // Act & Assert
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Events.UserCreated"));
    Assert.True(_filterService.ShouldIncludeEvent("MyApp.Commands.UserUpdate"));
    Assert.True(_filterService.ShouldIncludeEvent("AnyApp.Orders.OrderCreated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Test.UserCreated"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Events.UserDebugEvent"));
    Assert.False(_filterService.ShouldIncludeEvent("MyApp.Events.OrderUpdated")); // Doesn't match any include pattern
  }

  private async Task<bool> CheckEventInclusionAsync(string eventType, SemaphoreSlim semaphore)
  {
    await semaphore.WaitAsync();
    try
    {
      return _filterService.ShouldIncludeEvent(eventType);
    }
    finally
    {
      semaphore.Release();
    }
  }
}