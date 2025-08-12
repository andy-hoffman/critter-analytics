using System;
using System.IO;
using System.Threading.Tasks;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Shouldly;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Buffering;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.IntegrationTests;

/// <summary>
/// Simple integration tests that work with the actual implementation
/// </summary>
public class SimpleIntegrationTests : IAsyncLifetime
{
    private const string ConnectionString = "Host=localhost;Port=5432;Database=analytics_test;Username=postgres;Password=postgres";
    private IServiceProvider _serviceProvider = null!;
    private IDocumentStore _documentStore = null!;
    private string _testDataPath = null!;

    public async Task InitializeAsync()
    {
        // Ensure database exists
        await EnsureDatabaseExists();
        
        // Create test data directory
        _testDataPath = Path.Combine(Path.GetTempPath(), $"analytics_test_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDataPath);
        
        // Setup services
        var services = new ServiceCollection();
        
        services.AddLogging(builder => builder
            .AddConsole()
            .SetMinimumLevel(LogLevel.Debug));
        
        services.AddMarten(opts =>
        {
            opts.Connection(ConnectionString);
            // Ensure schema is created automatically
            opts.DatabaseSchemaName = "public";
            // Let Marten handle schema creation
        });
        
        // Configure analytics options
        var analyticsOptions = new AnalyticsOptions
        {
            Storage = new StorageOptions
            {
                Provider = StorageProvider.LocalFileSystem,
                BasePath = _testDataPath
            },
            RealTimeExport = new RealTimeExportOptions
            {
                BufferSize = 100,
                BatchSize = 10,
                FlushInterval = TimeSpan.FromSeconds(1)
            },
            EnableRealTimeExport = true
        };
        
        services.AddSingleton(analyticsOptions);
        services.AddSingleton<IStorageProvider>(sp => 
        {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var logger = loggerFactory.CreateLogger<LocalFileStorageProvider>();
            return new LocalFileStorageProvider(logger, analyticsOptions.Storage.BasePath);
        });
        services.AddSingleton<IEventBuffer>(sp => 
        {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var logger = loggerFactory.CreateLogger<ChannelEventBuffer>();
            var options = sp.GetRequiredService<AnalyticsOptions>();
            return new ChannelEventBuffer(
                options.RealTimeExport.BufferSize,
                BufferFullStrategy.Drop,  // or get from options if available
                logger);
        });
        
        _serviceProvider = services.BuildServiceProvider();
        _documentStore = _serviceProvider.GetRequiredService<IDocumentStore>();
        
        // Skip database cleanup - let Marten handle schema creation
        // await CleanDatabase(); // This might hang if store isn't properly initialized
    }

    public async Task DisposeAsync()
    {
        // Cleanup
        if (Directory.Exists(_testDataPath))
        {
            Directory.Delete(_testDataPath, recursive: true);
        }
        
        if (_serviceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }
        
        await Task.CompletedTask;
    }

    [Fact]
    public async Task BufferAndStorage_WorkTogether()
    {
        // Arrange
        var buffer = _serviceProvider.GetRequiredService<IEventBuffer>();
        var storage = _serviceProvider.GetRequiredService<IStorageProvider>();
        
        // Act - Add events to buffer
        var testEvent = new BufferedEvent
        {
            Event = new TestEvent { Id = Guid.NewGuid(), Name = "Test Event" },
            StreamId = Guid.NewGuid().ToString(),
            StreamType = "TestStream",
            Timestamp = DateTimeOffset.UtcNow
        };
        
        var added = buffer.TryAdd(testEvent);
        
        // Assert
        added.ShouldBeTrue();
        buffer.Count.ShouldBe(1);
        
        // Test storage
        var testData = "Test data content"u8.ToArray();
        using var stream = new MemoryStream(testData);
        var path = await storage.WriteAsync(stream, "test/file.txt");
        
        path.ShouldNotBeNullOrEmpty();
        
        var exists = await storage.ExistsAsync("test/file.txt");
        exists.ShouldBeTrue();
    }
    
    [Fact]
    public async Task MartenEvents_CanBeStored()
    {
        // Arrange
        using var session = _documentStore.LightweightSession();
        var streamId = Guid.NewGuid();
        
        // Act
        session.Events.StartStream<TestAggregate>(streamId, new TestEvent 
        { 
            Id = Guid.NewGuid(), 
            Name = "Event 1" 
        });
        
        session.Events.Append(streamId, new TestEvent 
        { 
            Id = Guid.NewGuid(), 
            Name = "Event 2" 
        });
        
        await session.SaveChangesAsync();
        
        // Assert
        var events = await session.Events.FetchStreamAsync(streamId);
        events.ShouldNotBeNull();
        events.Count.ShouldBe(2);
    }
    
    [Fact]
    public async Task ExportCheckpoint_CanBeSaved()
    {
        // Arrange
        using var session = _documentStore.LightweightSession();
        
        var checkpoint = new ExportCheckpoint
        {
            ScheduleName = "test-schedule",
            Timestamp = DateTime.UtcNow,
            EventSequence = 100,
            RecordCounts = new Dictionary<string, long>
            {
                ["events"] = 50,
                ["aggregates"] = 25
            }
        };
        
        // Act
        session.Store(checkpoint);
        await session.SaveChangesAsync();
        
        // Assert
        var loaded = await session.LoadAsync<ExportCheckpoint>(checkpoint.Id);
        loaded.ShouldNotBeNull();
        loaded.ScheduleName.ShouldBe("test-schedule");
        loaded.EventSequence.ShouldBe(100);
        loaded.RecordCounts["events"].ShouldBe(50);
    }
    
    [Fact]
    public async Task ComponentExportResult_CanBeCreated()
    {
        // Arrange & Act
        var result = ComponentExportResult.CreateSuccess(
            type: "EventStreams",
            recordCount: 100,
            duration: TimeSpan.FromSeconds(5),
            lastSequence: 500
        );
        
        // Assert
        result.ShouldNotBeNull();
        result.Success.ShouldBeTrue();
        result.Type.ShouldBe("EventStreams");
        result.RecordCount.ShouldBe(100);
        result.Duration.ShouldBe(TimeSpan.FromSeconds(5));
        result.LastSequence.ShouldBe(500);
        result.ErrorMessage.ShouldBeNull();
        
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
    
    private async Task CleanDatabase()
    {
        try
        {
            // Use a session to ensure connection is properly established
            using var session = _documentStore.LightweightSession();
            
            // Only clean if we can connect
            await _documentStore.Advanced.Clean.DeleteAllDocumentsAsync();
            await _documentStore.Advanced.Clean.DeleteAllEventDataAsync();
        }
        catch (Exception ex)
        {
            // Log but don't fail - database might be clean already
            Console.WriteLine($"Warning: Could not clean database: {ex.Message}");
        }
    }
}

// Test models
public class TestEvent
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

public class TestAggregate
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; }
}