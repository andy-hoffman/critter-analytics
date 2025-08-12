using System;
using System.Collections.Generic;

namespace Critter.Analytics.Core.Configuration
{
  public class StorageOptions
  {
    public StorageProvider Provider { get; set; } = StorageProvider.Local;
    
    public string BasePath { get; set; } = "./analytics-exports";
    
    // Connection string for cloud providers
    public string? ConnectionString { get; set; }
    
    // Common properties for all providers
    public string? BucketName { get; set; }
    public string? ContainerName { get; set; }
    public string? Region { get; set; }
    public string? Prefix { get; set; }
    public string? ProjectId { get; set; } // For Google Cloud
    public string? LocalPath { get; set; }
    
    // Performance and reliability settings
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);
    public int MaxConcurrentUploads { get; set; } = 3;
    public int BufferSize { get; set; } = 1024 * 1024; // 1MB
    public bool EnableMultipartUpload { get; set; } = true;
    public int PartSize { get; set; } = 5 * 1024 * 1024; // 5MB
    
    public S3StorageOptions S3 { get; set; } = new();
    
    public void Validate()
    {
      if (string.IsNullOrWhiteSpace(BasePath))
        throw new ArgumentException("BasePath cannot be null or empty", nameof(BasePath));
      
      switch (Provider)
      {
        case StorageProvider.S3:
          S3?.Validate();
          break;
        case StorageProvider.Local:
        case StorageProvider.LocalFileSystem:
          break;
        case StorageProvider.AzureBlob:
        case StorageProvider.GoogleCloud:
          break;
        default:
          throw new ArgumentOutOfRangeException(nameof(Provider), Provider, "Unknown storage provider");
      }
    }
  }
  
  public class S3StorageOptions
  {
    public string BucketName { get; set; } = string.Empty;
    
    public string Region { get; set; } = "us-east-1";
    
    public string AccessKeyId { get; set; } = string.Empty;
    
    public string SecretAccessKey { get; set; } = string.Empty;
    
    public string Prefix { get; set; } = string.Empty;
    
    public Dictionary<string, string> AdditionalProperties { get; set; } = new();
    
    public void Validate()
    {
      if (string.IsNullOrWhiteSpace(BucketName))
        throw new ArgumentException("S3 BucketName cannot be null or empty", nameof(BucketName));
      
      if (string.IsNullOrWhiteSpace(Region))
        throw new ArgumentException("S3 Region cannot be null or empty", nameof(Region));
    }
  }
}