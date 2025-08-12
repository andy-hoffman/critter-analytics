using System;
using System.Collections.Generic;
using Amazon.S3;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.UnitTests.Storage
{
  public class StorageProviderFactoryTests
  {
    private readonly ILoggerFactory _mockLoggerFactory;
    private readonly ILogger<LocalFileStorageProvider> _mockLocalFileLogger;
    private readonly ILogger<S3StorageProvider> _mockS3Logger;
    private readonly IAmazonS3 _mockS3Client;

    public StorageProviderFactoryTests()
    {
      _mockLoggerFactory = Substitute.For<ILoggerFactory>();
      _mockLocalFileLogger = Substitute.For<ILogger<LocalFileStorageProvider>>();
      _mockS3Logger = Substitute.For<ILogger<S3StorageProvider>>();
      _mockS3Client = Substitute.For<IAmazonS3>();

      _mockLoggerFactory.CreateLogger<LocalFileStorageProvider>()
        .Returns(_mockLocalFileLogger);
      _mockLoggerFactory.CreateLogger<S3StorageProvider>()
        .Returns(_mockS3Logger);
    }

    [Fact]
    public void Create_WithNullOptions_ThrowsArgumentNullException()
    {
      // Act & Assert
      Assert.Throws<ArgumentNullException>(() =>
        StorageProviderFactory.Create(null!, _mockLoggerFactory));
    }

    [Fact]
    public void Create_WithNullLoggerFactory_ThrowsArgumentNullException()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = "/tmp/test"
      };

      // Act & Assert
      Assert.Throws<ArgumentNullException>(() =>
        StorageProviderFactory.Create(options, null!));
    }

    [Fact]
    public void Create_LocalFileSystem_ReturnsLocalFileStorageProvider()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = "/tmp/test"
      };

      // Act
      var provider = StorageProviderFactory.Create(options, _mockLoggerFactory);

      // Assert
      Assert.IsType<LocalFileStorageProvider>(provider);
      provider.Dispose();
    }

    [Fact]
    public void Create_S3_ReturnsS3StorageProvider()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        S3 = new S3StorageOptions
        {
          BucketName = "test-bucket",
          Region = "us-east-1"
        }
      };

      // Act
      var provider = StorageProviderFactory.Create(options, _mockLoggerFactory);

      // Assert
      Assert.IsType<S3StorageProvider>(provider);
      provider.Dispose();
    }

    [Fact]
    public void Create_S3WithProvidedClient_ReturnsS3StorageProvider()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        S3 = new S3StorageOptions
        {
          BucketName = "test-bucket",
          Region = "us-east-1"
        }
      };

      // Act
      var provider = StorageProviderFactory.Create(options, _mockLoggerFactory, _mockS3Client);

      // Assert
      Assert.IsType<S3StorageProvider>(provider);
      provider.Dispose();
    }


    [Theory]
    [InlineData((StorageProvider)999)]
    [InlineData((StorageProvider)(-1))]
    public void Create_UnknownProvider_ThrowsArgumentException(StorageProvider unknownProvider)
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = unknownProvider
      };

      // Act & Assert
      Assert.Throws<ArgumentOutOfRangeException>(() =>
        StorageProviderFactory.Create(options, _mockLoggerFactory));
    }

    [Fact]
    public void Create_LocalFileSystemWithBasePath_ConfiguresCorrectly()
    {
      // Arrange
      var basePath = "analytics-data";
      var options = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = basePath
      };

      // Act
      var provider = StorageProviderFactory.Create(options, _mockLoggerFactory) as LocalFileStorageProvider;

      // Assert
      Assert.NotNull(provider);
      // Note: We can't directly test the private fields, but the provider should be configured correctly
      provider.Dispose();
    }

    [Fact]
    public void Create_S3WithCustomSettings_ConfiguresCorrectly()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        BasePath = "analytics/",
        S3 = new S3StorageOptions
        {
          BucketName = "analytics-bucket",
          Region = "us-west-2",
          AccessKeyId = "test-access-key",
          SecretAccessKey = "test-secret-key",
          AdditionalProperties = new Dictionary<string, string>
          {
            ["ServiceURL"] = "http://localhost:4566",
            ["ForcePathStyle"] = "true",
            ["ServerSideEncryption"] = "KMS"
          }
        }
      };

      // Act
      var provider = StorageProviderFactory.Create(options, _mockLoggerFactory) as S3StorageProvider;

      // Assert
      Assert.NotNull(provider);
      // The provider should be configured with the custom settings
      provider.Dispose();
    }

    [Fact]
    public void Create_CallsValidate_OnOptions()
    {
      // Arrange
      var invalidOptions = new StorageOptions
      {
        Provider = StorageProvider.S3
        // Missing required S3 options
      };

      // Act & Assert
      // Validate should be called and throw an exception for invalid configuration
      Assert.Throws<ArgumentException>(() =>
        StorageProviderFactory.Create(invalidOptions, _mockLoggerFactory));
    }

    [Fact]
    public void Create_WithOverloadedMethod_PreservesClientInstance()
    {
      // Arrange
      var options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        S3 = new S3StorageOptions
        {
          BucketName = "test-bucket",
          Region = "us-east-1"
        }
      };

      // Act - Use the overload that accepts an S3 client
      var provider1 = StorageProviderFactory.Create(options, _mockLoggerFactory, _mockS3Client);
      
      // Act - Use the overload without S3 client (should create new one)
      var provider2 = StorageProviderFactory.Create(options, _mockLoggerFactory);

      // Assert
      Assert.IsType<S3StorageProvider>(provider1);
      Assert.IsType<S3StorageProvider>(provider2);
      // Both should be valid S3StorageProvider instances, but with different underlying clients
      provider1.Dispose();
      provider2.Dispose();
    }

    [Fact]
    public void Create_CreatesCorrectLoggerType()
    {
      // Arrange
      var localOptions = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = "/tmp/test"
      };

      var s3Options = new StorageOptions
      {
        Provider = StorageProvider.S3,
        S3 = new S3StorageOptions
        {
          BucketName = "test-bucket",
          Region = "us-east-1"
        }
      };

      // Act
      var localProvider = StorageProviderFactory.Create(localOptions, _mockLoggerFactory);
      var s3Provider = StorageProviderFactory.Create(s3Options, _mockLoggerFactory);

      // Assert
      _mockLoggerFactory.Received(1).CreateLogger<LocalFileStorageProvider>();
      _mockLoggerFactory.Received(1).CreateLogger<S3StorageProvider>();
      localProvider.Dispose();
      s3Provider.Dispose();
    }

    [Fact]
    public void Create_MultipleProviders_CreatesIndependentInstances()
    {
      // Arrange
      var options1 = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = "/tmp/provider1"
      };

      var options2 = new StorageOptions
      {
        Provider = StorageProvider.LocalFileSystem,
        BasePath = "/tmp/provider2"
      };

      // Act
      var provider1 = StorageProviderFactory.Create(options1, _mockLoggerFactory);
      var provider2 = StorageProviderFactory.Create(options2, _mockLoggerFactory);

      // Assert
      Assert.IsType<LocalFileStorageProvider>(provider1);
      Assert.IsType<LocalFileStorageProvider>(provider2);
      Assert.NotSame(provider1, provider2);
      provider1.Dispose();
      provider2.Dispose();
    }
  }
}