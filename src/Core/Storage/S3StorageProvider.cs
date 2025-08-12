using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Configuration;

namespace Critter.Analytics.Core.Storage
{
  public class S3StorageProvider : BaseStorageProvider
  {
    private readonly IAmazonS3 _s3Client;
    private readonly S3StorageOptions _options;
    private const long MultipartThreshold = 50 * 1024 * 1024; // 50MB
    private const int MaxRetries = 3;

    public S3StorageProvider(IAmazonS3 s3Client, S3StorageOptions options, ILogger<S3StorageProvider> logger)
      : base(logger, options?.Prefix ?? "")
    {
      _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
      _options = options ?? throw new ArgumentNullException(nameof(options));

      if (string.IsNullOrWhiteSpace(_options.BucketName))
        throw new ArgumentException("S3 bucket name cannot be null or empty", nameof(options));
    }

    public override async Task<string> WriteAsync(Stream data, string path, CancellationToken cancellationToken = default)
    {
      try
      {
        ValidateStream(data);
        var key = NormalizePath(path);
        var size = GetStreamSize(data);

        if (size > MultipartThreshold || size == -1)
        {
          return await WriteMultipartAsync(data, key, cancellationToken);
        }
        else
        {
          return await WriteSinglePartAsync(data, key, cancellationToken);
        }
      }
      catch (Exception ex) when (!(ex is StorageException))
      {
        Logger.LogError(ex, "Failed to write to S3 path: {Path}", path);
        throw new StorageException($"Failed to write to S3 path: {path}", "S3", path, "Write", ex);
      }
    }

    public override async Task<Stream> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        var key = NormalizePath(path);
        
        return await ExecuteWithRetry(async ct =>
        {
          var request = new GetObjectRequest
          {
            BucketName = _options.BucketName,
            Key = key
          };

          var response = await _s3Client.GetObjectAsync(request, ct);
          Logger.LogDebug("Reading S3 object: {Key} ({Size} bytes)", key, response.ContentLength);
          return response.ResponseStream;
        }, MaxRetries, cancellationToken: cancellationToken);
      }
      catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
      {
        throw new FileNotFoundException($"S3 object not found: {path}");
      }
      catch (Exception ex) when (!(ex is StorageException) && !(ex is FileNotFoundException))
      {
        Logger.LogError(ex, "Failed to read from S3 path: {Path}", path);
        throw new StorageException($"Failed to read from S3 path: {path}", "S3", path, "Read", ex);
      }
    }

    public override async Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        var key = NormalizePath(path);
        
        return await ExecuteWithRetry(async ct =>
        {
          try
          {
            await _s3Client.GetObjectMetadataAsync(_options.BucketName, key, ct);
            Logger.LogTrace("S3 object exists: {Key}", key);
            return true;
          }
          catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
          {
            Logger.LogTrace("S3 object does not exist: {Key}", key);
            return false;
          }
        }, MaxRetries, cancellationToken: cancellationToken);
      }
      catch (Exception ex) when (!(ex is StorageException))
      {
        Logger.LogError(ex, "Failed to check existence of S3 path: {Path}", path);
        throw new StorageException($"Failed to check existence of S3 path: {path}", "S3", path, "Exists", ex);
      }
    }

    public override async Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        var key = NormalizePath(path);
        
        await ExecuteWithRetry(async ct =>
        {
          var request = new DeleteObjectRequest
          {
            BucketName = _options.BucketName,
            Key = key
          };

          await _s3Client.DeleteObjectAsync(request, ct);
          Logger.LogDebug("Deleted S3 object: {Key}", key);
        }, MaxRetries, cancellationToken: cancellationToken);
      }
      catch (Exception ex) when (!(ex is StorageException))
      {
        Logger.LogError(ex, "Failed to delete S3 path: {Path}", path);
        throw new StorageException($"Failed to delete S3 path: {path}", "S3", path, "Delete", ex);
      }
    }

    public override async Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
      try
      {
        // Try to list objects in the bucket (with limit 1)
        var request = new ListObjectsV2Request
        {
          BucketName = _options.BucketName,
          MaxKeys = 1
        };

        await _s3Client.ListObjectsV2Async(request, cancellationToken);
        Logger.LogTrace("S3 health check passed");
        return true;
      }
      catch (Exception ex)
      {
        Logger.LogWarning(ex, "S3 health check failed");
        return false;
      }
    }

    public override async Task<Dictionary<string, string>> GetMetadataAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        var key = NormalizePath(path);
        
        return await ExecuteWithRetry(async ct =>
        {
          var metadata = await _s3Client.GetObjectMetadataAsync(_options.BucketName, key, ct);
          
          var result = new Dictionary<string, string>
          {
            ["Size"] = metadata.ContentLength.ToString(),
            ["ETag"] = metadata.ETag ?? string.Empty,
            ["ContentType"] = metadata.Headers.ContentType ?? "application/octet-stream",
            ["LastModified"] = metadata.LastModified?.ToString() ?? string.Empty,
            ["Provider"] = "S3"
          };

          // Add S3-specific metadata
          if (!string.IsNullOrEmpty(metadata.ServerSideEncryptionMethod))
            result["ServerSideEncryption"] = metadata.ServerSideEncryptionMethod;

          if (!string.IsNullOrEmpty(metadata.StorageClass))
            result["StorageClass"] = metadata.StorageClass;

          // Add custom metadata
          foreach (var key in metadata.Metadata.Keys)
          {
            var value = metadata.Metadata[key];
            if (!string.IsNullOrEmpty(value))
            {
              result[$"Metadata.{key}"] = value;
            }
          }

          Logger.LogTrace("Retrieved metadata for S3 object {Key}: {MetadataCount} properties", key, result.Count);
          return result;
        }, MaxRetries, cancellationToken: cancellationToken);
      }
      catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
      {
        throw new FileNotFoundException($"S3 object not found: {path}");
      }
      catch (Exception ex) when (!(ex is StorageException) && !(ex is FileNotFoundException))
      {
        Logger.LogError(ex, "Failed to get metadata for S3 path: {Path}", path);
        throw new StorageException($"Failed to get metadata for S3 path: {path}", "S3", path, "GetMetadata", ex);
      }
    }

    public override async Task<IReadOnlyList<string>> ListAsync(string pathPrefix, CancellationToken cancellationToken = default)
    {
      try
      {
        var prefix = NormalizePath(pathPrefix);
        var objects = new List<string>();
        
        return await ExecuteWithRetry(async ct =>
        {
          string? continuationToken = null;
          
          do
          {
            var request = new ListObjectsV2Request
            {
              BucketName = _options.BucketName,
              Prefix = prefix,
              MaxKeys = 1000,
              ContinuationToken = continuationToken
            };

            var response = await _s3Client.ListObjectsV2Async(request, ct);
            objects.AddRange(response.S3Objects.Select(obj => RemoveBasePath(obj.Key)));
            continuationToken = response.NextContinuationToken;
            
          } while (continuationToken != null);

          Logger.LogDebug("Listed {Count} S3 objects with prefix: {Prefix}", objects.Count, prefix);
          return objects.AsReadOnly() as IReadOnlyList<string>;
        }, MaxRetries, cancellationToken: cancellationToken);
      }
      catch (Exception ex) when (!(ex is StorageException))
      {
        Logger.LogError(ex, "Failed to list S3 objects with prefix: {PathPrefix}", pathPrefix);
        throw new StorageException($"Failed to list S3 objects with prefix: {pathPrefix}", "S3", pathPrefix, "List", ex);
      }
    }

    public async Task<string> GeneratePresignedUrlAsync(string path, TimeSpan expiration, CancellationToken cancellationToken = default)
    {
      try
      {
        var key = NormalizePath(path);
        var request = new GetPreSignedUrlRequest
        {
          BucketName = _options.BucketName,
          Key = key,
          Verb = HttpVerb.GET,
          Expires = DateTime.UtcNow.Add(expiration)
        };

        var url = await _s3Client.GetPreSignedURLAsync(request);
        Logger.LogDebug("Generated presigned URL for {Key}, expires in {Expiration}", key, expiration);
        return url;
      }
      catch (Exception ex)
      {
        Logger.LogError(ex, "Failed to generate presigned URL for S3 path: {Path}", path);
        throw new StorageException($"Failed to generate presigned URL for S3 path: {path}", "S3", path, "GeneratePresignedUrl", ex);
      }
    }

    private async Task<string> WriteSinglePartAsync(Stream data, string key, CancellationToken cancellationToken)
    {
      return await ExecuteWithRetry(async ct =>
      {
        var request = new PutObjectRequest
        {
          BucketName = _options.BucketName,
          Key = key,
          InputStream = data,
          ContentType = GetContentType(Path.GetExtension(key)),
          ServerSideEncryptionMethod = GetEncryptionMethod()
        };

        // Add custom metadata if configured
        AddCustomMetadata(request);

        var response = await _s3Client.PutObjectAsync(request, ct);
        Logger.LogDebug("Wrote S3 object: {Key} (ETag: {ETag})", key, response.ETag);
        return key;
      }, MaxRetries, cancellationToken: cancellationToken);
    }

    private async Task<string> WriteMultipartAsync(Stream data, string key, CancellationToken cancellationToken)
    {
      string? uploadId = null;
      var completedParts = new List<PartETag>();

      try
      {
        // Initiate multipart upload
        var initiateRequest = new InitiateMultipartUploadRequest
        {
          BucketName = _options.BucketName,
          Key = key,
          ContentType = GetContentType(Path.GetExtension(key)),
          ServerSideEncryptionMethod = GetEncryptionMethod()
        };

        AddCustomMetadata(initiateRequest);

        var initiateResponse = await _s3Client.InitiateMultipartUploadAsync(initiateRequest, cancellationToken);
        uploadId = initiateResponse.UploadId;
        Logger.LogDebug("Initiated multipart upload for {Key} (UploadId: {UploadId})", key, uploadId);

        // Upload parts
        const int partSize = 10 * 1024 * 1024; // 10MB per part
        var buffer = new byte[partSize];
        var partNumber = 1;

        while (true)
        {
          var bytesRead = await data.ReadAsync(buffer.AsMemory(0, partSize), cancellationToken);
          if (bytesRead == 0)
            break;

          var partData = new MemoryStream(buffer, 0, bytesRead);
          var partETag = await UploadPartWithRetry(uploadId, key, partNumber, partData, cancellationToken);
          completedParts.Add(new PartETag(partNumber, partETag));
          
          Logger.LogTrace("Uploaded part {PartNumber} for {Key} ({Size} bytes)", partNumber, key, bytesRead);
          partNumber++;
        }

        // Complete multipart upload
        var completeRequest = new CompleteMultipartUploadRequest
        {
          BucketName = _options.BucketName,
          Key = key,
          UploadId = uploadId,
          PartETags = completedParts
        };

        var completeResponse = await _s3Client.CompleteMultipartUploadAsync(completeRequest, cancellationToken);
        Logger.LogDebug("Completed multipart upload for {Key} ({Parts} parts, ETag: {ETag})", 
          key, completedParts.Count, completeResponse.ETag);
        
        return key;
      }
      catch (Exception)
      {
        // Abort multipart upload on failure
        if (!string.IsNullOrEmpty(uploadId))
        {
          try
          {
            await _s3Client.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
            {
              BucketName = _options.BucketName,
              Key = key,
              UploadId = uploadId
            }, cancellationToken);
            
            Logger.LogWarning("Aborted multipart upload for {Key} (UploadId: {UploadId})", key, uploadId);
          }
          catch (Exception abortEx)
          {
            Logger.LogError(abortEx, "Failed to abort multipart upload for {Key} (UploadId: {UploadId})", key, uploadId);
          }
        }
        throw;
      }
    }

    private async Task<string> UploadPartWithRetry(string uploadId, string key, int partNumber, Stream partData, CancellationToken cancellationToken)
    {
      return await ExecuteWithRetry(async ct =>
      {
        partData.Position = 0; // Reset stream position for retry
        
        var request = new UploadPartRequest
        {
          BucketName = _options.BucketName,
          Key = key,
          UploadId = uploadId,
          PartNumber = partNumber,
          InputStream = partData
        };

        var response = await _s3Client.UploadPartAsync(request, ct);
        return response.ETag;
      }, MaxRetries, cancellationToken: cancellationToken);
    }

    private string GetContentType(string extension)
    {
      return extension?.ToLowerInvariant() switch
      {
        ".parquet" => "application/octet-stream",
        ".json" => "application/json",
        ".txt" => "text/plain",
        ".csv" => "text/csv",
        _ => "application/octet-stream"
      };
    }

    private ServerSideEncryptionMethod GetEncryptionMethod()
    {
      if (_options.AdditionalProperties.TryGetValue("ServerSideEncryption", out var encryption))
      {
        return encryption.ToUpperInvariant() switch
        {
          "AES256" => ServerSideEncryptionMethod.AES256,
          "KMS" => ServerSideEncryptionMethod.AWSKMS,
          _ => ServerSideEncryptionMethod.None
        };
      }
      return ServerSideEncryptionMethod.AES256; // Default to AES256
    }

    private void AddCustomMetadata(PutObjectRequest request)
    {
      foreach (var kvp in _options.AdditionalProperties.Where(p => p.Key.StartsWith("Metadata.")))
      {
        var key = kvp.Key.Substring("Metadata.".Length);
        request.Metadata[key] = kvp.Value;
      }
    }

    private void AddCustomMetadata(InitiateMultipartUploadRequest request)
    {
      foreach (var kvp in _options.AdditionalProperties.Where(p => p.Key.StartsWith("Metadata.")))
      {
        var key = kvp.Key.Substring("Metadata.".Length);
        request.Metadata[key] = kvp.Value;
      }
    }

    private string RemoveBasePath(string s3Key)
    {
      if (string.IsNullOrEmpty(BasePath))
        return s3Key;
        
      var normalizedBasePath = BasePath.Trim('/') + "/";
      return s3Key.StartsWith(normalizedBasePath) 
        ? s3Key.Substring(normalizedBasePath.Length)
        : s3Key;
    }

    protected override bool IsRetriableException(Exception exception)
    {
      if (base.IsRetriableException(exception))
        return true;

      return exception switch
      {
        AmazonS3Exception s3Ex => s3Ex.StatusCode switch
        {
          HttpStatusCode.InternalServerError => true,
          HttpStatusCode.BadGateway => true,
          HttpStatusCode.ServiceUnavailable => true,
          HttpStatusCode.GatewayTimeout => true,
          HttpStatusCode.RequestTimeout => true,
          HttpStatusCode.TooManyRequests => true,
          _ => false
        },
        _ => false
      };
    }

    public override void Dispose()
    {
      _s3Client?.Dispose();
      base.Dispose();
    }
  }
}