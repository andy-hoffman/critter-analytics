using System;
using System.Threading.Tasks;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Critter.Analytics.Core.Configuration;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Fixtures;

public class IntegrationTestFixture : IAsyncLifetime
{
  private IHost _host = null!;
  public const string ConnectionString = "Host=localhost;Port=5432;Database=analytics_tests;Username=postgres;Password=postgres";
  
  public IDocumentStore Store => _host.Services.GetRequiredService<IDocumentStore>();
  public IServiceProvider Services => _host.Services;
  
  public async Task InitializeAsync()
  {
    // Ensure the analytics_tests database exists
    await EnsureDatabaseExistsAsync();
    
    // Build minimal host with just the services we need
    _host = Host.CreateDefaultBuilder()
      .ConfigureServices((context, services) =>
      {
        // Add logging
        services.AddLogging(builder =>
        {
          builder.AddConsole();
          builder.SetMinimumLevel(LogLevel.Warning); // Reduce noise in tests
        });
        
        // Configure Marten with localhost PostgreSQL
        services.AddMarten(opts =>
        {
          opts.Connection(ConnectionString);
          
          // Add analytics library with minimal configuration
          var analyticsOptions = new AnalyticsOptions
          {
            Storage = new StorageOptions
            {
              Provider = StorageProvider.LocalFileSystem,
              BasePath = "/tmp/analytics-tests"
            },
            RealTimeExport = new RealTimeExportOptions
            {
              BufferSize = 100,
              BatchSize = 10,
              FlushInterval = TimeSpan.FromSeconds(1)
            },
            EnableRealTimeExport = true
          };
          
          // Register analytics services directly
          services.AddSingleton(analyticsOptions);
          
          // Register core analytics services
          services.AddLogging();
          services.AddSingleton<Core.Abstractions.IStorageProvider>(sp => 
          {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var logger = loggerFactory.CreateLogger<Core.Storage.LocalFileStorageProvider>();
            return new Core.Storage.LocalFileStorageProvider(logger, analyticsOptions.Storage.BasePath);
          });
          services.AddSingleton<Core.Abstractions.IEventBuffer, Core.Buffering.ChannelEventBuffer>();
        });
      })
      .Build();
      
    await _host.StartAsync();
  }
  
  public async Task DisposeAsync()
  {
    if (_host != null)
    {
      await _host.StopAsync();
      _host.Dispose();
    }
  }
  
  public async Task ResetDatabaseAsync()
  {
    // Clean all documents and events
    using var session = Store.LightweightSession();
    await Store.Advanced.Clean.DeleteAllDocumentsAsync();
    await Store.Advanced.Clean.DeleteAllEventDataAsync();
  }
  
  private async Task EnsureDatabaseExistsAsync()
  {
    try
    {
      // Try to connect to the target database first
      using var testConnection = new Npgsql.NpgsqlConnection(ConnectionString);
      await testConnection.OpenAsync();
      await testConnection.CloseAsync();
    }
    catch
    {
      // If it fails, connect to postgres database and create analytics_tests
      var masterConnectionString = "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=postgres";
      using var masterConnection = new Npgsql.NpgsqlConnection(masterConnectionString);
      await masterConnection.OpenAsync();
      
      using var command = new Npgsql.NpgsqlCommand(
        "SELECT 1 FROM pg_database WHERE datname='analytics_tests'", 
        masterConnection);
      var exists = await command.ExecuteScalarAsync();
      
      if (exists == null)
      {
        using var createCommand = new Npgsql.NpgsqlCommand(
          "CREATE DATABASE analytics_tests", 
          masterConnection);
        await createCommand.ExecuteNonQueryAsync();
      }
    }
  }
}

// Collection definition for shared fixture
[CollectionDefinition("Integration")]
public class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture>
{
}