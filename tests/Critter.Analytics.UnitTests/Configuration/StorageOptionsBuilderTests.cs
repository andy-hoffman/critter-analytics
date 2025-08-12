using System;
using Xunit;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.UnitTests.Configuration
{
  public class StorageOptionsBuilderTests
  {
    [Fact]
    public void UseLocalFileSystem_WithDefaultPath_ConfiguresCorrectly()
    {
      var builder = new StorageOptionsBuilder();
      var options = builder
        .UseLocalFileSystem()
        .Build();
      
      Assert.Equal(StorageProvider.LocalFileSystem, options.Provider);
      Assert.Equal("./analytics-exports", options.BasePath);
    }
    
    [Fact]
    public void UseLocalFileSystem_WithCustomPath_ConfiguresCorrectly()
    {
      var builder = new StorageOptionsBuilder();
      var options = builder
        .UseLocalFileSystem("/custom/path")
        .Build();
      
      Assert.Equal(StorageProvider.LocalFileSystem, options.Provider);
      Assert.Equal("/custom/path", options.BasePath);
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void UseLocalFileSystem_WithInvalidPath_ThrowsException(string path)
    {
      var builder = new StorageOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.UseLocalFileSystem(path));
    }
    
    [Fact]
    public void UseS3_WithBucketAndRegion_ConfiguresCorrectly()
    {
      var builder = new StorageOptionsBuilder();
      var options = builder
        .UseS3("my-bucket", "us-west-2")
        .Build();
      
      Assert.Equal(StorageProvider.S3, options.Provider);
      Assert.Equal("my-bucket", options.S3.BucketName);
      Assert.Equal("us-west-2", options.S3.Region);
    }
    
    [Fact]
    public void UseS3_WithDefaultRegion_UsesDefaultRegion()
    {
      var builder = new StorageOptionsBuilder();
      var options = builder
        .UseS3("my-bucket")
        .Build();
      
      Assert.Equal(StorageProvider.S3, options.Provider);
      Assert.Equal("my-bucket", options.S3.BucketName);
      Assert.Equal("us-east-1", options.S3.Region);
    }
    
    [Theory]
    [InlineData("", "us-east-1")]
    [InlineData(null, "us-east-1")]
    [InlineData("   ", "us-east-1")]
    [InlineData("my-bucket", "")]
    [InlineData("my-bucket", null)]
    [InlineData("my-bucket", "   ")]
    public void UseS3_WithInvalidParameters_ThrowsException(string bucket, string region)
    {
      var builder = new StorageOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.UseS3(bucket, region));
    }
    
    [Fact]
    public void UseS3_WithConfiguration_ConfiguresCorrectly()
    {
      var builder = new StorageOptionsBuilder();
      var options = builder
        .UseS3(s3 => s3
          .WithBucket("configured-bucket")
          .WithRegion("eu-west-1")
          .WithCredentials("access-key", "secret-key")
          .WithPrefix("exports/")
          .WithAdditionalProperty("ServerSideEncryption", "AES256"))
        .Build();
      
      Assert.Equal(StorageProvider.S3, options.Provider);
      Assert.Equal("configured-bucket", options.S3.BucketName);
      Assert.Equal("eu-west-1", options.S3.Region);
      Assert.Equal("access-key", options.S3.AccessKeyId);
      Assert.Equal("secret-key", options.S3.SecretAccessKey);
      Assert.Equal("exports/", options.S3.Prefix);
      Assert.Equal("AES256", options.S3.AdditionalProperties["ServerSideEncryption"]);
    }
    
  }
  
  public class S3StorageOptionsBuilderTests
  {
    [Fact]
    public void WithBucket_SetsValue()
    {
      var builder = new S3StorageOptionsBuilder();
      var options = builder
        .WithBucket("test-bucket")
        .Build();
      
      Assert.Equal("test-bucket", options.BucketName);
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void WithBucket_WithInvalidValue_ThrowsException(string bucket)
    {
      var builder = new S3StorageOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.WithBucket(bucket));
    }
    
    [Fact]
    public void WithRegion_SetsValue()
    {
      var builder = new S3StorageOptionsBuilder();
      var options = builder
        .WithBucket("test")
        .WithRegion("ap-southeast-1")
        .Build();
      
      Assert.Equal("ap-southeast-1", options.Region);
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void WithRegion_WithInvalidValue_ThrowsException(string region)
    {
      var builder = new S3StorageOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.WithRegion(region));
    }
    
    [Fact]
    public void WithCredentials_SetsValues()
    {
      var builder = new S3StorageOptionsBuilder();
      var options = builder
        .WithBucket("test")
        .WithCredentials("access-key", "secret-key")
        .Build();
      
      Assert.Equal("access-key", options.AccessKeyId);
      Assert.Equal("secret-key", options.SecretAccessKey);
    }
    
    [Theory]
    [InlineData("", "secret")]
    [InlineData(null, "secret")]
    [InlineData("   ", "secret")]
    [InlineData("access", "")]
    [InlineData("access", null)]
    [InlineData("access", "   ")]
    public void WithCredentials_WithInvalidValues_ThrowsException(string accessKey, string secretKey)
    {
      var builder = new S3StorageOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.WithCredentials(accessKey, secretKey));
    }
    
    [Fact]
    public void WithPrefix_SetsValue()
    {
      var builder = new S3StorageOptionsBuilder();
      var options = builder
        .WithBucket("test")
        .WithPrefix("analytics/")
        .Build();
      
      Assert.Equal("analytics/", options.Prefix);
    }
    
    [Fact]
    public void WithPrefix_WithNull_SetsEmpty()
    {
      var builder = new S3StorageOptionsBuilder();
      var options = builder
        .WithBucket("test")
        .WithPrefix(null)
        .Build();
      
      Assert.Equal(string.Empty, options.Prefix);
    }
    
    [Fact]
    public void WithAdditionalProperty_SetsProperty()
    {
      var builder = new S3StorageOptionsBuilder();
      var options = builder
        .WithBucket("test")
        .WithAdditionalProperty("Key1", "Value1")
        .WithAdditionalProperty("Key2", "Value2")
        .Build();
      
      Assert.Equal("Value1", options.AdditionalProperties["Key1"]);
      Assert.Equal("Value2", options.AdditionalProperties["Key2"]);
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void WithAdditionalProperty_WithInvalidKey_ThrowsException(string key)
    {
      var builder = new S3StorageOptionsBuilder();
      
      Assert.Throws<ArgumentException>(() => builder.WithAdditionalProperty(key, "value"));
    }
  }
}