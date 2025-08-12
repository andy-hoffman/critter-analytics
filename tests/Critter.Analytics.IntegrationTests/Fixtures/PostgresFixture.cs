using System;
using System.Threading.Tasks;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Weasel.Core;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Fixtures;

/// <summary>
/// Shared fixture for PostgreSQL database connection
/// Assumes PostgreSQL is running on localhost:5432 with postgres/postgres credentials
/// </summary>
public class PostgresFixture : IAsyncLifetime
{
    private const string ConnectionString = "Host=localhost;Port=5432;Database=analytics_test;Username=postgres;Password=postgres";
    
    public IDocumentStore DocumentStore { get; private set; } = null!;
    public IServiceProvider ServiceProvider { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // Ensure database exists
        await EnsureDatabaseExists();
        
        // Create service collection
        var services = new ServiceCollection();
        
        // Add logging
        services.AddLogging(builder => builder
            .AddConsole()
            .SetMinimumLevel(LogLevel.Debug));
        
        // Configure Marten
        services.AddMarten(opts =>
        {
            opts.Connection(ConnectionString);
            // Schema will be created automatically by ApplyAllConfiguredChangesToDatabaseAsync()
            opts.DatabaseSchemaName = "analytics_test";
            
            // Configure test documents
            opts.Schema.For<TestDocument>().UseOptimisticConcurrency(false);
        });
        
        ServiceProvider = services.BuildServiceProvider();
        DocumentStore = ServiceProvider.GetRequiredService<IDocumentStore>();
        
        // Apply schema changes and ensure clean state
        await DocumentStore.Advanced.Clean.CompletelyRemoveAllAsync();
        await DocumentStore.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
    }

    public async Task DisposeAsync()
    {
        if (ServiceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }
        
        await Task.CompletedTask;
    }
    
    private async Task EnsureDatabaseExists()
    {
        var masterConnectionString = "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=postgres";
        
        await using var conn = new NpgsqlConnection(masterConnectionString);
        await conn.OpenAsync();
        
        // Check if database exists
        await using var checkCmd = new NpgsqlCommand(
            "SELECT 1 FROM pg_database WHERE datname = 'analytics_test'", 
            conn);
        
        var exists = await checkCmd.ExecuteScalarAsync();
        
        if (exists == null)
        {
            // Create database
            await using var createCmd = new NpgsqlCommand(
                "CREATE DATABASE analytics_test", 
                conn);
            await createCmd.ExecuteNonQueryAsync();
        }
    }
    
    /// <summary>
    /// Clean the database for a fresh test state
    /// </summary>
    public async Task CleanDatabaseAsync()
    {
        await DocumentStore.Advanced.Clean.CompletelyRemoveAllAsync();
        await DocumentStore.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
    }
    
    public async Task<IDocumentSession> CreateSessionAsync()
    {
        return await Task.FromResult(DocumentStore.LightweightSession());
    }
    
    public async Task<IQuerySession> CreateQuerySessionAsync()
    {
        return await Task.FromResult(DocumentStore.QuerySession());
    }
}

// Test document for schema creation
public class TestDocument
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

// Test event for cleanup
public class TestCleanupEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Collection definition for tests that use PostgreSQL
/// </summary>
[CollectionDefinition("PostgreSQL")]
public class PostgresCollection : ICollectionFixture<PostgresFixture>
{
}