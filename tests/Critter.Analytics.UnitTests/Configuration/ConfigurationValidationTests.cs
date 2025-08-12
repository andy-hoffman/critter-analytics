using System;
using Xunit;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.UnitTests.Configuration
{
  public class ConfigurationValidationTests
  {
    [Fact]
    public void RealTimeExportOptions_Validate_WithValidOptions_DoesNotThrow()
    {
      var options = new RealTimeExportOptions
      {
        BufferSize = 10_000,
        BatchSize = 1_000,
        FlushInterval = TimeSpan.FromMinutes(1),
        MaxBatchAge = TimeSpan.FromMinutes(2),
        OptimalFileSize = 50 * 1024 * 1024,
        MaxConcurrentWrites = 3
      };
      
      options.Validate(); // Should not throw
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RealTimeExportOptions_Validate_WithInvalidBufferSize_ThrowsException(int bufferSize)
    {
      var options = new RealTimeExportOptions { BufferSize = bufferSize };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RealTimeExportOptions_Validate_WithInvalidBatchSize_ThrowsException(int batchSize)
    {
      var options = new RealTimeExportOptions { BatchSize = batchSize };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Fact]
    public void RealTimeExportOptions_Validate_WithBatchSizeGreaterThanBufferSize_ThrowsException()
    {
      var options = new RealTimeExportOptions
      {
        BufferSize = 1_000,
        BatchSize = 2_000
      };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RealTimeExportOptions_Validate_WithInvalidFlushInterval_ThrowsException(int minutes)
    {
      var options = new RealTimeExportOptions
      {
        FlushInterval = TimeSpan.FromMinutes(minutes)
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Fact]
    public void RealTimeExportOptions_Validate_WithMaxBatchAgeLessThanFlushInterval_ThrowsException()
    {
      var options = new RealTimeExportOptions
      {
        FlushInterval = TimeSpan.FromMinutes(2),
        MaxBatchAge = TimeSpan.FromMinutes(1)
      };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    [Fact]
    public void CircuitBreakerOptions_Validate_WithValidOptions_DoesNotThrow()
    {
      var options = new CircuitBreakerOptions
      {
        FailureThreshold = 5,
        RecoveryTimeout = TimeSpan.FromMinutes(1),
        SamplingDuration = TimeSpan.FromMinutes(2),
        MinimumThroughput = 10
      };
      
      options.Validate(); // Should not throw
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CircuitBreakerOptions_Validate_WithInvalidFailureThreshold_ThrowsException(int threshold)
    {
      var options = new CircuitBreakerOptions { FailureThreshold = threshold };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CircuitBreakerOptions_Validate_WithInvalidRecoveryTimeout_ThrowsException(int minutes)
    {
      var options = new CircuitBreakerOptions
      {
        RecoveryTimeout = TimeSpan.FromMinutes(minutes)
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Fact]
    public void BackpressureOptions_Validate_WithValidOptions_DoesNotThrow()
    {
      var options = new BackpressureOptions
      {
        HighWaterMark = 0.8,
        LowWaterMark = 0.6,
        ThrottleDelay = TimeSpan.FromMilliseconds(100)
      };
      
      options.Validate(); // Should not throw
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(1.1)]
    [InlineData(-0.1)]
    public void BackpressureOptions_Validate_WithInvalidHighWaterMark_ThrowsException(double waterMark)
    {
      var options = new BackpressureOptions { HighWaterMark = waterMark };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(1.1)]
    [InlineData(-0.1)]
    public void BackpressureOptions_Validate_WithInvalidLowWaterMark_ThrowsException(double waterMark)
    {
      var options = new BackpressureOptions { LowWaterMark = waterMark };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Fact]
    public void BackpressureOptions_Validate_WithLowWaterMarkGreaterThanHigh_ThrowsException()
    {
      var options = new BackpressureOptions
      {
        HighWaterMark = 0.6,
        LowWaterMark = 0.8
      };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    [Fact]
    public void BackpressureOptions_Validate_WithNegativeThrottleDelay_ThrowsException()
    {
      var options = new BackpressureOptions
      {
        ThrottleDelay = TimeSpan.FromMilliseconds(-1)
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => options.Validate());
    }
    
    [Fact]
    public void S3StorageOptions_Validate_WithValidOptions_DoesNotThrow()
    {
      var options = new S3StorageOptions
      {
        BucketName = "test-bucket",
        Region = "us-east-1"
      };
      
      options.Validate(); // Should not throw
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void S3StorageOptions_Validate_WithInvalidBucketName_ThrowsException(string bucketName)
    {
      var options = new S3StorageOptions { BucketName = bucketName };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void S3StorageOptions_Validate_WithInvalidRegion_ThrowsException(string region)
    {
      var options = new S3StorageOptions
      {
        BucketName = "test-bucket",
        Region = region
      };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    
    [Fact]
    public void StorageOptions_Validate_WithLocalFileSystem_DoesNotThrow()
    {
      var options = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = "/tmp/exports"
      };
      
      options.Validate(); // Should not throw
    }
    
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void StorageOptions_Validate_WithInvalidBasePath_ThrowsException(string basePath)
    {
      var options = new StorageOptions { BasePath = basePath };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    [Fact]
    public void StorageOptions_Validate_WithNullBasePath_ThrowsException()
    {
      var options = new StorageOptions { BasePath = null! };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
    
    [Fact]
    public void StorageOptions_Validate_WithS3Provider_ValidatesS3Options()
    {
      var options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        S3 = new S3StorageOptions { BucketName = "" } // Invalid
      };
      
      Assert.Throws<ArgumentException>(() => options.Validate());
    }
  }
}