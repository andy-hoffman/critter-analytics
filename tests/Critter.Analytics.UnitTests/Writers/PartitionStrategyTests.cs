using Critter.Analytics.Core.Writers;
using Xunit;

namespace Critter.Analytics.UnitTests.Writers;

public class PartitionStrategyTests
{
  [Fact]
  public void DefaultPartitionStrategy_GetPartitionPath_GeneratesHiveStylePath()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var partitionInfo = new PartitionInfo
    {
      EventType = "OrderPlaced",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero)
    };

    // Act
    var path = strategy.GetPartitionPath(partitionInfo);

    // Assert
    Assert.Equal("event_type=orderplaced/year=2024/month=08/day=07/hour=14", path);
  }

  [Fact]
  public void DefaultPartitionStrategy_GetFileName_GeneratesUniqueFileName()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var partitionInfo = new PartitionInfo
    {
      EventType = "OrderPlaced",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero)
    };

    // Act
    var fileName1 = strategy.GetFileName(partitionInfo);
    var fileName2 = strategy.GetFileName(partitionInfo, 123);

    // Assert
    Assert.EndsWith(".parquet", fileName1);
    Assert.Contains("20240807_1430", fileName1);
    Assert.Contains("000123", fileName2);
  }

  [Fact]
  public void DefaultPartitionStrategy_ParsePartitionPath_ReturnsValidPartitionInfo()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var path = "event_type=orderplaced/year=2024/month=08/day=07/hour=14";

    // Act
    var partitionInfo = strategy.ParsePartitionPath(path);

    // Assert
    Assert.NotNull(partitionInfo);
    Assert.Equal("orderplaced", partitionInfo.EventType);
    Assert.Equal(2024, partitionInfo.Timestamp.Year);
    Assert.Equal(8, partitionInfo.Timestamp.Month);
    Assert.Equal(7, partitionInfo.Timestamp.Day);
    Assert.Equal(14, partitionInfo.Timestamp.Hour);
  }

  [Theory]
  [InlineData("")]
  [InlineData("invalid=format/missing=year")]
  public void DefaultPartitionStrategy_ParsePartitionPath_WithInvalidPath_ReturnsNull(string invalidPath)
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();

    // Act
    var result = strategy.ParsePartitionPath(invalidPath);

    // Assert
    Assert.Null(result);
  }

  [Fact]
  public void DefaultPartitionStrategy_ParsePartitionPath_WithSimplePath_ReturnsPartialInfo()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();

    // Act
    var result = strategy.ParsePartitionPath("simple/path");

    // Assert
    Assert.NotNull(result);
    Assert.Equal("simple", result.EventType);
    // Timestamp will be a default value since no date info is provided
  }

  [Fact]
  public void PartitionConfig_HourlyByEventType_GeneratesCorrectPath()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy(PartitionConfig.HourlyByEventType);
    var partitionInfo = new PartitionInfo
    {
      EventType = "UserRegistered",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero)
    };

    // Act
    var path = strategy.GetPartitionPath(partitionInfo);

    // Assert
    Assert.Equal("event_type=userregistered/2024-08-07/hour=14", path);
  }

  [Fact]
  public void PartitionConfig_DailyByEventType_GeneratesCorrectPath()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy(PartitionConfig.DailyByEventType);
    var partitionInfo = new PartitionInfo
    {
      EventType = "PaymentProcessed",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero)
    };

    // Act
    var path = strategy.GetPartitionPath(partitionInfo);

    // Assert
    Assert.Equal("event_type=paymentprocessed/2024-08-07", path);
  }

  [Fact]
  public void PartitionConfig_Simple_GeneratesNonHiveStylePath()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy(PartitionConfig.Simple);
    var partitionInfo = new PartitionInfo
    {
      EventType = "InventoryUpdated", 
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero)
    };

    // Act
    var path = strategy.GetPartitionPath(partitionInfo);

    // Assert
    Assert.Equal("inventoryupdated/2024-08/07", path);
  }

  [Fact]
  public void DefaultPartitionStrategy_WithCustomPartitions_IncludesCustomValues()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var partitionInfo = new PartitionInfo
    {
      EventType = "OrderPlaced",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero),
      CustomPartitions = new Dictionary<string, string>
      {
        { "tenant", "customer-123" },
        { "region", "us-west" }
      }
    };

    // Act
    var path = strategy.GetPartitionPath(partitionInfo);

    // Assert
    Assert.Contains("region=us-west", path);
    Assert.Contains("tenant=customer-123", path);
  }

  [Theory]
  [InlineData("Test Event", "test_event")]
  [InlineData("Order\\Placed", "order_placed")]
  [InlineData("User:Login", "user_login")]
  [InlineData("File<Upload>", "file_upload")]
  [InlineData("Payment|Failed", "payment_failed")]
  [InlineData("", "unknown")]
  public void DefaultPartitionStrategy_SanitizesPathComponents(string input, string expected)
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var partitionInfo = new PartitionInfo
    {
      EventType = input,
      Timestamp = DateTimeOffset.UtcNow
    };

    // Act
    var path = strategy.GetPartitionPath(partitionInfo);

    // Assert
    Assert.Contains($"event_type={expected}", path);
  }

  [Fact]
  public void DefaultPartitionStrategy_WithFilePrefix_IncludesInFileName()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var partitionInfo = new PartitionInfo
    {
      EventType = "OrderPlaced",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero),
      FilePrefix = "batch-export"
    };

    // Act
    var fileName = strategy.GetFileName(partitionInfo);

    // Assert
    Assert.StartsWith("batch_export_", fileName);
  }

  [Fact]
  public void DefaultPartitionStrategy_WithFileSuffix_IncludesInFileName()
  {
    // Arrange
    var strategy = new DefaultPartitionStrategy();
    var partitionInfo = new PartitionInfo
    {
      EventType = "OrderPlaced",
      Timestamp = new DateTimeOffset(2024, 8, 7, 14, 30, 0, TimeSpan.Zero),
      FileSuffix = "v2"
    };

    // Act
    var fileName = strategy.GetFileName(partitionInfo);

    // Assert
    Assert.Contains("_v2.parquet", fileName);
  }
}