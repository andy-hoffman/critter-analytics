using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;
using Marten;
using Marten.Events;
using Marten.Events.Daemon;
using Marten.Services;
using Marten.Subscriptions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Monitoring;
using Critter.Analytics.Marten.Subscriptions;
using Xunit;

namespace Critter.Analytics.UnitTests.Marten;

public class AnalyticsEventSubscriptionTests
{
  private readonly IEventBuffer _buffer;
  private readonly ILogger<AnalyticsEventSubscription> _logger;
  private readonly IAnalyticsMetrics _metrics;
  private readonly AnalyticsEventSubscription _subscription;
  
  public AnalyticsEventSubscriptionTests()
  {
    _buffer = Substitute.For<IEventBuffer>();
    _logger = Substitute.For<ILogger<AnalyticsEventSubscription>>();
    _metrics = Substitute.For<IAnalyticsMetrics>();
    _subscription = new AnalyticsEventSubscription(_buffer, _logger, _metrics);
  }
  
  [Fact]
  public void Constructor_RequiresBuffer()
  {
    Should.Throw<ArgumentNullException>(() => 
      new AnalyticsEventSubscription(null!, _logger, _metrics));
  }
  
  [Fact]
  public void Constructor_RequiresLogger()
  {
    Should.Throw<ArgumentNullException>(() => 
      new AnalyticsEventSubscription(_buffer, null!, _metrics));
  }
  
  [Fact]
  public void Constructor_RequiresMetrics()
  {
    Should.Throw<ArgumentNullException>(() => 
      new AnalyticsEventSubscription(_buffer, _logger, null!));
  }
  
  [Fact]
  public void Constructor_SetsSubscriptionName()
  {
    _subscription.SubscriptionName.ShouldBe("AnalyticsExport");
  }
  
  [Fact]
  public async Task DisposeAsync_CompletesSuccessfully()
  {
    // Act
    await _subscription.DisposeAsync();
    
    // Assert - should not throw
    Should.NotThrow(() => { });
  }
  
  [Fact]
  public async Task ChangeListener_AfterCommit_CompletesSuccessfully()
  {
    // Arrange
    var listener = new AnalyticsChangeListener(_logger);
    var session = Substitute.For<IDocumentSession>();
    var changeSet = Substitute.For<IChangeSet>();
    
    // Act
    await listener.AfterCommitAsync(session, changeSet, CancellationToken.None);
    
    // Assert - should not throw
    Should.NotThrow(() => { });
  }
  
  [Fact]
  public async Task ChangeListener_BeforeCommit_CompletesSuccessfully()
  {
    // Arrange
    var listener = new AnalyticsChangeListener(_logger);
    var session = Substitute.For<IDocumentSession>();
    var changeSet = Substitute.For<IChangeSet>();
    
    // Act
    await listener.BeforeCommitAsync(session, changeSet, CancellationToken.None);
    
    // Assert - should not throw
    Should.NotThrow(() => { });
  }
}