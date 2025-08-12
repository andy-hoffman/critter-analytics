using System;
using Amazon.S3;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.Core.Storage
{
  public static class StorageProviderFactory
  {
    public static IStorageProvider Create(StorageOptions options, ILoggerFactory loggerFactory)
    {
      if (options == null)
        throw new ArgumentNullException(nameof(options));
      
      if (loggerFactory == null)
        throw new ArgumentNullException(nameof(loggerFactory));

      options.Validate();

      return options.Provider switch
      {
        StorageProvider.LocalFileSystem => CreateLocalFileStorageProvider(options, loggerFactory),
        StorageProvider.S3 => CreateS3StorageProvider(options, loggerFactory),
        _ => throw new ArgumentException($"Unknown storage provider: {options.Provider}")
      };
    }

    public static IStorageProvider Create(StorageOptions options, ILoggerFactory loggerFactory, IAmazonS3? s3Client)
    {
      if (options == null)
        throw new ArgumentNullException(nameof(options));
      
      if (loggerFactory == null)
        throw new ArgumentNullException(nameof(loggerFactory));

      options.Validate();

      return options.Provider switch
      {
        StorageProvider.LocalFileSystem => CreateLocalFileStorageProvider(options, loggerFactory),
        StorageProvider.S3 => CreateS3StorageProvider(options, loggerFactory, s3Client),
        _ => throw new ArgumentException($"Unknown storage provider: {options.Provider}")
      };
    }

    private static LocalFileStorageProvider CreateLocalFileStorageProvider(StorageOptions options, ILoggerFactory loggerFactory)
    {
      var logger = loggerFactory.CreateLogger<LocalFileStorageProvider>();
      return new LocalFileStorageProvider(logger, options.BasePath);
    }

    private static S3StorageProvider CreateS3StorageProvider(StorageOptions options, ILoggerFactory loggerFactory, IAmazonS3? s3Client = null)
    {
      var logger = loggerFactory.CreateLogger<S3StorageProvider>();
      
      // Create S3 client if not provided
      var client = s3Client ?? CreateS3Client(options.S3);
      
      return new S3StorageProvider(client, options.S3, logger);
    }

    private static IAmazonS3 CreateS3Client(S3StorageOptions s3Options)
    {
      var config = new AmazonS3Config
      {
        RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(s3Options.Region)
      };

      // Check for custom endpoint (useful for testing with LocalStack/MinIO)
      if (s3Options.AdditionalProperties.TryGetValue("ServiceURL", out var serviceUrl))
      {
        config.ServiceURL = serviceUrl;
        config.ForcePathStyle = true; // Required for LocalStack/MinIO
      }

      // Check for custom path style setting
      if (s3Options.AdditionalProperties.TryGetValue("ForcePathStyle", out var forcePathStyle) &&
          bool.TryParse(forcePathStyle, out var forcePathStyleBool))
      {
        config.ForcePathStyle = forcePathStyleBool;
      }

      // Create client with explicit credentials if provided
      if (!string.IsNullOrWhiteSpace(s3Options.AccessKeyId) && !string.IsNullOrWhiteSpace(s3Options.SecretAccessKey))
      {
        var credentials = new Amazon.Runtime.BasicAWSCredentials(s3Options.AccessKeyId, s3Options.SecretAccessKey);
        return new AmazonS3Client(credentials, config);
      }

      // Use default credentials (environment variables, IAM roles, etc.)
      return new AmazonS3Client(config);
    }
  }
}