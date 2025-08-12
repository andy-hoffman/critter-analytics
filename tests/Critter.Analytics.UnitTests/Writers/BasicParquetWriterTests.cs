using System.Data;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Writers;
using Critter.Analytics.UnitTests.Mocks;
using Xunit;

namespace Critter.Analytics.UnitTests.Writers;

public class BasicParquetWriterTests : IDisposable
{
  private readonly MockStorageProvider _mockStorage;
  private readonly IPartitionStrategy _mockPartitionStrategy;
  private readonly ILogger<BasicParquetWriter> _mockLogger;
  private readonly BasicParquetWriter _writer;

  public BasicParquetWriterTests()
  {
    _mockStorage = new MockStorageProvider();
    _mockPartitionStrategy = Substitute.For<IPartitionStrategy>();
    _mockLogger = Substitute.For<ILogger<BasicParquetWriter>>();

    _writer = new BasicParquetWriter(_mockStorage, _mockPartitionStrategy, _mockLogger);

    // Default partition strategy behavior
    _mockPartitionStrategy.GetFileName(Arg.Any<PartitionInfo>())
      .Returns(args => $"test_{DateTimeOffset.UtcNow:yyyyMMdd_HHmm}_{Guid.NewGuid():N}.parquet");
    _mockPartitionStrategy.GetPartitionPath(Arg.Any<PartitionInfo>())
      .Returns("event_type=testevent/year=2024/month=08/day=07");
  }

  [Fact]
  public async Task WriteAsync_WithValidRecords_WritesToStorage()
  {
    // Arrange
    var records = new List<TestEvent>
    {
      new() { Id = Guid.NewGuid(), Name = "Test1", Timestamp = DateTimeOffset.UtcNow, Count = 1 },
      new() { Id = Guid.NewGuid(), Name = "Test2", Timestamp = DateTimeOffset.UtcNow, Count = 2 }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "TestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var result = await _writer.WriteAsync(records, partitionInfo);

    // Assert
    Assert.NotEmpty(result);
    Assert.Single(_mockStorage.Files);
    Assert.Contains("event_type=testevent", result);
  }

  [Fact]
  public async Task WriteAsync_WithEmptyRecords_ReturnsEmpty()
  {
    // Arrange
    var records = new List<TestEvent>();
    var partitionInfo = new PartitionInfo
    {
      EventType = "TestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var result = await _writer.WriteAsync(records, partitionInfo);

    // Assert
    Assert.Empty(result);
    Assert.Empty(_mockStorage.Files);
  }

  [Fact]
  public async Task WriteAsync_WithNullRecords_ThrowsArgumentNullException()
  {
    // Arrange
    List<TestEvent> records = null!;
    var partitionInfo = new PartitionInfo
    {
      EventType = "TestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act & Assert
    await Assert.ThrowsAsync<ArgumentNullException>(() => 
      _writer.WriteAsync(records, partitionInfo));
  }

  [Fact]
  public async Task WriteAsync_WithParquetWriteOptions_UsesOptions()
  {
    // Arrange
    var records = new List<TestEvent>
    {
      new() { Id = Guid.NewGuid(), Name = "Test", Timestamp = DateTimeOffset.UtcNow, Count = 1 }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "TestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    var options = new ParquetWriteOptions
    {
      Compression = CompressionAlgorithm.Gzip
    };

    // Act
    var result = await _writer.WriteAsync(records, partitionInfo, options);

    // Assert
    Assert.NotEmpty(result);
    Assert.Single(_mockStorage.Files);
  }

  [Fact]
  public async Task WriteAsync_UpdatesStatistics()
  {
    // Arrange
    var records = new List<TestEvent>
    {
      new() { Id = Guid.NewGuid(), Name = "Test1", Timestamp = DateTimeOffset.UtcNow, Count = 1 },
      new() { Id = Guid.NewGuid(), Name = "Test2", Timestamp = DateTimeOffset.UtcNow, Count = 2 }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "TestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    await _writer.WriteAsync(records, partitionInfo);
    var stats = _writer.GetStats();

    // Assert
    Assert.Equal(1, stats.FilesWritten);
    Assert.True(stats.TotalBytesWritten > 0);
    Assert.Single(stats.PartitionRecordCounts);
  }

  [Fact]
  public async Task WriteAsync_MultiplePartitions_TracksStatsSeparately()
  {
    // Arrange
    var records1 = new List<TestEvent>
    {
      new() { Id = Guid.NewGuid(), Name = "Test1", Timestamp = DateTimeOffset.UtcNow, Count = 1 }
    };

    var records2 = new List<TestEvent>
    {
      new() { Id = Guid.NewGuid(), Name = "Test2", Timestamp = DateTimeOffset.UtcNow, Count = 2 },
      new() { Id = Guid.NewGuid(), Name = "Test3", Timestamp = DateTimeOffset.UtcNow, Count = 3 }
    };

    var partition1 = new PartitionInfo
    {
      EventType = "TestEvent1",
      Timestamp = DateTimeOffset.UtcNow
    };

    var partition2 = new PartitionInfo
    {
      EventType = "TestEvent2", 
      Timestamp = DateTimeOffset.UtcNow
    };

    _mockPartitionStrategy.GetPartitionPath(partition1)
      .Returns("event_type=testevent1/year=2024/month=08/day=07");
    _mockPartitionStrategy.GetPartitionPath(partition2)
      .Returns("event_type=testevent2/year=2024/month=08/day=07");

    // Act
    await _writer.WriteAsync(records1, partition1);
    await _writer.WriteAsync(records2, partition2);
    var stats = _writer.GetStats();

    // Assert
    Assert.Equal(2, stats.FilesWritten);
    Assert.Equal(2, stats.PartitionRecordCounts.Count);
    Assert.Equal(1, stats.PartitionRecordCounts["event_type=testevent1/year=2024/month=08/day=07"]);
    Assert.Equal(2, stats.PartitionRecordCounts["event_type=testevent2/year=2024/month=08/day=07"]);
  }

  [Fact] 
  public async Task WriteAsync_WithComplexTypes_ConvertsToDataTable()
  {
    // Arrange
    var records = new List<ComplexTestEvent>
    {
      new()
      {
        Id = Guid.NewGuid(),
        Status = TestStatus.Active,
        Created = DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromMinutes(30),
        Metadata = new Dictionary<string, object> { { "key", "value" } }
      }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "ComplexTestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var result = await _writer.WriteAsync(records, partitionInfo);

    // Assert
    Assert.NotEmpty(result);
    Assert.Single(_mockStorage.Files);
  }

  [Fact]
  public async Task WriteAsync_WithNullableProperties_HandlesNulls()
  {
    // Arrange
    var records = new List<NullableTestEvent>
    {
      new() { Id = 1, Name = "Test", OptionalValue = null, OptionalDate = null },
      new() { Id = 2, Name = null, OptionalValue = 42, OptionalDate = DateTimeOffset.UtcNow }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "NullableTestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var result = await _writer.WriteAsync(records, partitionInfo);

    // Assert
    Assert.NotEmpty(result);
    Assert.Single(_mockStorage.Files);
  }

  [Fact]
  public void ConfigureCompression_DoesNotThrow()
  {
    // Arrange
    var settings = CompressionSettings.Analytics;

    // Act & Assert
    _writer.ConfigureCompression(settings);
  }

  [Fact]
  public async Task FlushAsync_DoesNotThrow()
  {
    // Act & Assert
    await _writer.FlushAsync();
  }

  [Fact]
  public void GetStats_InitialState_ReturnsEmptyStats()
  {
    // Act
    var stats = _writer.GetStats();

    // Assert
    Assert.Equal(0, stats.ActiveWriters);
    Assert.Equal(0, stats.TotalRecordsBuffered);
    Assert.Equal(0, stats.TotalMemoryUsed);
    Assert.Equal(0, stats.FilesWritten);
    Assert.Equal(0, stats.TotalBytesWritten);
    Assert.Empty(stats.PartitionRecordCounts);
    Assert.Empty(stats.CompressionStats);
  }

  [Fact]
  public async Task WriteAsync_StorageProviderThrows_PropagatesException()
  {
    // Arrange
    _mockStorage.ShouldThrowOnWrite = true;
    var records = new List<TestEvent>
    {
      new() { Id = Guid.NewGuid(), Name = "Test", Timestamp = DateTimeOffset.UtcNow, Count = 1 }
    };

    var partitionInfo = new PartitionInfo
    {
      EventType = "TestEvent",
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act & Assert
    await Assert.ThrowsAsync<InvalidOperationException>(() =>
      _writer.WriteAsync(records, partitionInfo));
  }

  [Fact]
  public void Constructor_WithNullStorageProvider_ThrowsArgumentNullException()
  {
    // Act & Assert
    Assert.Throws<ArgumentNullException>(() => 
      new BasicParquetWriter(null!, _mockPartitionStrategy, _mockLogger));
  }

  [Fact]
  public void Constructor_WithNullPartitionStrategy_UsesDefaultStrategy()
  {
    // Act
    var writer = new BasicParquetWriter(_mockStorage, null, _mockLogger);

    // Assert
    Assert.NotNull(writer);
  }

  [Fact]
  public void Constructor_WithNullLogger_UsesNullLogger()
  {
    // Act
    var writer = new BasicParquetWriter(_mockStorage, _mockPartitionStrategy, null);

    // Assert
    Assert.NotNull(writer);
  }

  public void Dispose()
  {
    _writer?.Dispose();
  }

  // Test data classes
  private class TestEvent
  {
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
    public int Count { get; set; }
  }

  private class ComplexTestEvent
  {
    public Guid Id { get; set; }
    public TestStatus Status { get; set; }
    public DateTimeOffset Created { get; set; }
    public TimeSpan Duration { get; set; }
    public Dictionary<string, object> Metadata { get; set; } = new();
  }

  private class NullableTestEvent
  {
    public int Id { get; set; }
    public string? Name { get; set; }
    public int? OptionalValue { get; set; }
    public DateTimeOffset? OptionalDate { get; set; }
  }

  private enum TestStatus
  {
    Inactive,
    Active,
    Pending
  }
}

