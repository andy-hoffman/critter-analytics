using System;
using System.Threading.Tasks;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Fixtures;

[Collection("Integration")]
public abstract class IntegrationTestBase : IAsyncLifetime
{
  protected readonly IntegrationTestFixture Fixture;
  protected IDocumentStore Store => Fixture.Store;
  protected IServiceProvider Services => Fixture.Services;
  
  protected IntegrationTestBase(IntegrationTestFixture fixture)
  {
    Fixture = fixture;
  }
  
  public virtual async Task InitializeAsync()
  {
    // Reset database state before each test
    await Fixture.ResetDatabaseAsync();
  }
  
  public virtual Task DisposeAsync()
  {
    return Task.CompletedTask;
  }
  
  protected IDocumentSession GetSession()
  {
    return Store.LightweightSession();
  }
  
  protected IQuerySession GetQuerySession()
  {
    return Store.QuerySession();
  }
  
  protected async Task<IDocumentSession> GetSessionAsync()
  {
    return await Task.FromResult(Store.LightweightSession());
  }
  
  protected T GetService<T>() where T : notnull
  {
    return Services.GetRequiredService<T>();
  }
  
  protected async Task SeedDataAsync<T>(params T[] documents) where T : class
  {
    using var session = GetSession();
    session.Store(documents);
    await session.SaveChangesAsync();
  }
  
  protected async Task<T?> LoadAsync<T>(Guid id) where T : class
  {
    using var session = GetQuerySession();
    return await session.LoadAsync<T>(id);
  }
}