using System;

namespace Critter.Analytics.Core.Configuration
{
  public class StorageOptionsBuilder
  {
    private readonly StorageOptions _options = new();
    
    public StorageOptionsBuilder UseLocal(string basePath = "./analytics-exports")
    {
      if (string.IsNullOrWhiteSpace(basePath))
        throw new ArgumentException("Base path cannot be null or empty", nameof(basePath));
      
      _options.Provider = StorageProvider.Local;
      _options.BasePath = basePath;
      _options.LocalPath = basePath;
      return this;
    }
    
    public StorageOptionsBuilder UseLocalFileSystem(string basePath = "./analytics-exports")
    {
      if (string.IsNullOrWhiteSpace(basePath))
        throw new ArgumentException("Base path cannot be null or empty", nameof(basePath));
      
      _options.Provider = StorageProvider.LocalFileSystem;
      _options.BasePath = basePath;
      _options.LocalPath = basePath;
      return this;
    }
    
    public StorageOptionsBuilder UseS3(string bucketName, string region = "us-east-1")
    {
      if (string.IsNullOrWhiteSpace(bucketName))
        throw new ArgumentException("Bucket name cannot be null or empty", nameof(bucketName));
      
      if (string.IsNullOrWhiteSpace(region))
        throw new ArgumentException("Region cannot be null or empty", nameof(region));
      
      _options.Provider = StorageProvider.S3;
      _options.BucketName = bucketName;
      _options.Region = region;
      _options.S3.BucketName = bucketName;
      _options.S3.Region = region;
      return this;
    }
    
    public StorageOptionsBuilder UseS3(Action<S3StorageOptionsBuilder> configure)
    {
      var builder = new S3StorageOptionsBuilder();
      configure(builder);
      _options.Provider = StorageProvider.S3;
      var s3Options = builder.Build();
      _options.S3 = s3Options;
      _options.BucketName = s3Options.BucketName;
      _options.Region = s3Options.Region;
      return this;
    }
    
    public StorageOptionsBuilder ConfigureAdvanced(Action<StorageOptions> configure)
    {
      configure(_options);
      return this;
    }
    
    public StorageOptions Build()
    {
      _options.Validate();
      return _options;
    }
  }
  
  public class S3StorageOptionsBuilder
  {
    private readonly S3StorageOptions _options = new();
    
    public S3StorageOptionsBuilder WithBucket(string bucketName)
    {
      if (string.IsNullOrWhiteSpace(bucketName))
        throw new ArgumentException("Bucket name cannot be null or empty", nameof(bucketName));
      
      _options.BucketName = bucketName;
      return this;
    }
    
    public S3StorageOptionsBuilder WithRegion(string region)
    {
      if (string.IsNullOrWhiteSpace(region))
        throw new ArgumentException("Region cannot be null or empty", nameof(region));
      
      _options.Region = region;
      return this;
    }
    
    public S3StorageOptionsBuilder WithCredentials(string accessKeyId, string secretAccessKey)
    {
      if (string.IsNullOrWhiteSpace(accessKeyId))
        throw new ArgumentException("Access key ID cannot be null or empty", nameof(accessKeyId));
      
      if (string.IsNullOrWhiteSpace(secretAccessKey))
        throw new ArgumentException("Secret access key cannot be null or empty", nameof(secretAccessKey));
      
      _options.AccessKeyId = accessKeyId;
      _options.SecretAccessKey = secretAccessKey;
      return this;
    }
    
    public S3StorageOptionsBuilder WithPrefix(string prefix)
    {
      _options.Prefix = prefix ?? string.Empty;
      return this;
    }
    
    public S3StorageOptionsBuilder WithAdditionalProperty(string key, string value)
    {
      if (string.IsNullOrWhiteSpace(key))
        throw new ArgumentException("Property key cannot be null or empty", nameof(key));
      
      _options.AdditionalProperties[key] = value;
      return this;
    }
    
    public S3StorageOptions Build()
    {
      _options.Validate();
      return _options;
    }
  }
  
}