using System.Data;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Parquet;
using Parquet.Data;
using Parquet.Schema;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.IntegrationTests.Writers;

public class ParquetWriterIntegrationTests : IDisposable
{
  private readonly string _tempDirectory;
  private readonly List<string> _tempFiles = new();
  
  public ParquetWriterIntegrationTests()
  {
    _tempDirectory = Path.Combine(Path.GetTempPath(), "parquet-tests", Guid.NewGuid().ToString());
    Directory.CreateDirectory(_tempDirectory);
  }

  public void Dispose()
  {
    // Clean up temp files
    foreach (var file in _tempFiles.Where(File.Exists))
    {
      File.Delete(file);
    }
    
    if (Directory.Exists(_tempDirectory))
    {
      Directory.Delete(_tempDirectory, true);
    }
  }

  [Fact]
  public async Task WriteAsync_CreatesValidParquetFile()
  {
    // Arrange
    var storageLogger = Substitute.For<ILogger<LocalFileStorageProvider>>();
    var storageProvider = new LocalFileStorageProvider(storageLogger, _tempDirectory);
    var logger = Substitute.For<ILogger<BasicParquetWriter>>();
    var writer = new BasicParquetWriter(storageProvider, logger: logger);

    var testData = new List<TestRecord>
    {
      new TestRecord { Id = 1, Name = "Test 1", CreatedAt = DateTime.UtcNow, IsActive = true, Price = 10.50m },
      new TestRecord { Id = 2, Name = "Test 2", CreatedAt = DateTime.UtcNow.AddHours(-1), IsActive = false, Price = 25.75m },
      new TestRecord { Id = 3, Name = "Test 3", CreatedAt = DateTime.UtcNow.AddDays(-1), IsActive = true, Price = null }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "TestRecord",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var filePath = await writer.WriteAsync(testData, partitionInfo);

    // Assert
    Assert.NotEmpty(filePath);
    _tempFiles.Add(Path.Combine(_tempDirectory, filePath));

    var fullFilePath = Path.Combine(_tempDirectory, filePath);
    Assert.True(File.Exists(fullFilePath), $"Parquet file should exist at {fullFilePath}");

    // Verify it's a valid Parquet file by checking schema
    var schema = await GetParquetSchema(fullFilePath);
    Assert.Contains("Id", schema.Select(f => f.Name));
    Assert.Contains("Name", schema.Select(f => f.Name));
    Assert.Contains("CreatedAt", schema.Select(f => f.Name));
    Assert.Contains("IsActive", schema.Select(f => f.Name));
    Assert.Contains("Price", schema.Select(f => f.Name));
    
    // Verify file has content (not empty)
    var fileInfo = new FileInfo(fullFilePath);
    Assert.True(fileInfo.Length > 100, "Parquet file should have substantial content");
  }

  [Fact]
  public async Task WriteAsync_WithLargeDataSet_CreatesValidParquetFile()
  {
    // Arrange
    var storageLogger = Substitute.For<ILogger<LocalFileStorageProvider>>();
    var storageProvider = new LocalFileStorageProvider(storageLogger, _tempDirectory);
    var logger = Substitute.For<ILogger<BasicParquetWriter>>();
    var writer = new BasicParquetWriter(storageProvider, logger: logger);

    // Generate large dataset (20,000 records to test row grouping)
    var testData = Enumerable.Range(1, 20000)
      .Select(i => new TestRecord
      {
        Id = i,
        Name = $"Record {i}",
        CreatedAt = DateTime.UtcNow.AddMinutes(-i),
        IsActive = i % 2 == 0,
        Price = i * 1.5m
      })
      .ToList();

    var partitionInfo = new PartitionInfo
    {
      EventType = "LargeTestRecord",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var filePath = await writer.WriteAsync(testData, partitionInfo);

    // Assert
    Assert.NotEmpty(filePath);
    _tempFiles.Add(Path.Combine(_tempDirectory, filePath));

    var fullFilePath = Path.Combine(_tempDirectory, filePath);
    Assert.True(File.Exists(fullFilePath));

    // Verify file size is reasonable (should be compressed)
    var fileInfo = new FileInfo(fullFilePath);
    Assert.True(fileInfo.Length > 1000, "File should have some content");
    Assert.True(fileInfo.Length < 10_000_000, "File should be compressed and not too large");

    // Sample read to verify structure
    var schema = await GetParquetSchema(fullFilePath);
    Assert.Contains("Id", schema.Select(f => f.Name));
    Assert.Contains("Name", schema.Select(f => f.Name));
    Assert.Contains("CreatedAt", schema.Select(f => f.Name));
    Assert.Contains("IsActive", schema.Select(f => f.Name));
    Assert.Contains("Price", schema.Select(f => f.Name));
  }

  [Fact]
  public async Task WriteAsync_WithDifferentCompressionMethods_CreatesValidFiles()
  {
    // Arrange
    var storageLogger = Substitute.For<ILogger<LocalFileStorageProvider>>();
    var storageProvider = new LocalFileStorageProvider(storageLogger, _tempDirectory);
    var logger = Substitute.For<ILogger<BasicParquetWriter>>();
    var writer = new BasicParquetWriter(storageProvider, logger: logger);

    var testData = new List<TestRecord>
    {
      new TestRecord { Id = 1, Name = "Compression Test", CreatedAt = DateTime.UtcNow, IsActive = true, Price = 100m }
    };

    var compressionAlgorithms = new[]
    {
      CompressionAlgorithm.None,
      CompressionAlgorithm.Snappy,
      CompressionAlgorithm.Gzip
    };

    // Act & Assert
    foreach (var compression in compressionAlgorithms)
    {
      var partitionInfo = new PartitionInfo
      {
        EventType = $"CompressionTest_{compression}",
        Timestamp = DateTimeOffset.UtcNow
      };

      var options = new ParquetWriteOptions
      {
        Compression = compression
      };

      var filePath = await writer.WriteAsync(testData, partitionInfo, options);
      Assert.NotEmpty(filePath);

      var fullFilePath = Path.Combine(_tempDirectory, filePath);
      _tempFiles.Add(fullFilePath);
      Assert.True(File.Exists(fullFilePath), $"File with {compression} compression should exist");

      // Verify it can be read
      var schema = await GetParquetSchema(fullFilePath);
      Assert.NotEmpty(schema);
    }
  }

  [Fact]
  public async Task WriteBatchAsync_WithBufferedEvents_CreatesValidParquetFiles()
  {
    // Arrange
    var storageLogger = Substitute.For<ILogger<LocalFileStorageProvider>>();
    var storageProvider = new LocalFileStorageProvider(storageLogger, _tempDirectory);
    var logger = Substitute.For<ILogger<BasicParquetWriter>>();
    var writer = new BasicParquetWriter(storageProvider, logger: logger);

    var events = new List<BufferedEvent>
    {
      new BufferedEvent
      {
        StreamId = "stream-1",
        StreamType = "TestStream",
        Timestamp = DateTime.UtcNow,
        Event = new { Id = 1, Message = "Event 1", Value = 42.5 }
      },
      new BufferedEvent
      {
        StreamId = "stream-2", 
        StreamType = "TestStream",
        Timestamp = DateTime.UtcNow.AddMinutes(-1),
        Event = new { Id = 2, Message = "Event 2", Value = 84.0 }
      }
    };

    // Act
    var writtenFiles = await writer.WriteBatchAsync(events, "test-partition");

    // Assert
    Assert.NotEmpty(writtenFiles);
    foreach (var filePath in writtenFiles)
    {
      var fullPath = Path.Combine(_tempDirectory, filePath);
      _tempFiles.Add(fullPath);
      Assert.True(File.Exists(fullPath), $"Batch file should exist: {fullPath}");
    }
  }

  [Fact]
  public async Task WriteAsync_WithEmptyDataSet_HandlesGracefully()
  {
    // Arrange
    var storageLogger = Substitute.For<ILogger<LocalFileStorageProvider>>();
    var storageProvider = new LocalFileStorageProvider(storageLogger, _tempDirectory);
    var logger = Substitute.For<ILogger<BasicParquetWriter>>();
    var writer = new BasicParquetWriter(storageProvider, logger: logger);

    var emptyData = new List<TestRecord>();
    var partitionInfo = new PartitionInfo
    {
      EventType = "EmptyTest",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var filePath = await writer.WriteAsync(emptyData, partitionInfo);

    // Assert
    Assert.Empty(filePath); // Should return empty string for no records
  }

  private async Task<List<Field>> GetParquetSchema(string filePath)
  {
    using var stream = File.OpenRead(filePath);
    using var reader = await ParquetReader.CreateAsync(stream);
    return reader.Schema.Fields.ToList();
  }

  public class TestRecord
  {
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsActive { get; set; }
    public decimal? Price { get; set; }
  }
}