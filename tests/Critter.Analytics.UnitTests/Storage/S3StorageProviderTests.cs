using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.UnitTests.Storage
{
  public class S3StorageProviderTests : IDisposable
  {
    private readonly IAmazonS3 _mockS3Client;
    private readonly ILogger<S3StorageProvider> _logger;
    private readonly S3StorageOptions _options;
    private readonly S3StorageProvider _provider;

    public S3StorageProviderTests()
    {
      _mockS3Client = Substitute.For<IAmazonS3>();
      _logger = Substitute.For<ILogger<S3StorageProvider>>();
      _options = new S3StorageOptions
      {
        BucketName = "test-bucket",
        Region = "us-east-1"
      };
      _provider = new S3StorageProvider(_mockS3Client, _options, _logger);
    }

    public void Dispose()
    {
      _provider?.Dispose();
    }

    [Fact]
    public void Constructor_WithNullS3Client_ThrowsArgumentNullException()
    {
      // Act & Assert
      Assert.Throws<ArgumentNullException>(() => 
        new S3StorageProvider(null!, _options, _logger));
    }

    [Fact]
    public void Constructor_WithNullOptions_ThrowsArgumentNullException()
    {
      // Act & Assert
      Assert.Throws<ArgumentNullException>(() => 
        new S3StorageProvider(_mockS3Client, null!, _logger));
    }

    [Fact]
    public void Constructor_WithEmptyBucketName_ThrowsArgumentException()
    {
      // Arrange
      var invalidOptions = new S3StorageOptions { BucketName = "", Region = "us-east-1" };

      // Act & Assert
      Assert.Throws<ArgumentException>(() => 
        new S3StorageProvider(_mockS3Client, invalidOptions, _logger));
    }

    [Fact]
    public async Task WriteAsync_SmallFile_UsesSinglePartUpload()
    {
      // Arrange
      var testData = "Small file content";
      var data = new MemoryStream(Encoding.UTF8.GetBytes(testData));
      var path = "small-file.txt";
      var expectedETag = "\"abc123\"";

      _mockS3Client.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
        .Returns(new PutObjectResponse { ETag = expectedETag });

      // Act
      var result = await _provider.WriteAsync(data, path);

      // Assert
      Assert.Equal(path, result);
      await _mockS3Client.Received(1).PutObjectAsync(
        Arg.Is<PutObjectRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path &&
          r.ContentType == "text/plain" &&
          r.ServerSideEncryptionMethod == ServerSideEncryptionMethod.AES256),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteAsync_LargeFile_UsesMultipartUpload()
    {
      // Arrange
      var largeData = new byte[60 * 1024 * 1024]; // 60MB - larger than threshold
      new Random().NextBytes(largeData);
      var data = new MemoryStream(largeData);
      var path = "large-file.bin";
      var uploadId = "test-upload-id";
      var expectedETag = "\"multipart-etag\"";

      // Mock initiate multipart upload
      _mockS3Client.InitiateMultipartUploadAsync(Arg.Any<InitiateMultipartUploadRequest>(), Arg.Any<CancellationToken>())
        .Returns(new InitiateMultipartUploadResponse { UploadId = uploadId });

      // Mock upload parts
      _mockS3Client.UploadPartAsync(Arg.Any<UploadPartRequest>(), Arg.Any<CancellationToken>())
        .Returns(callInfo => new UploadPartResponse 
        { 
          ETag = $"\"part-{callInfo.Arg<UploadPartRequest>().PartNumber}\"" 
        });

      // Mock complete multipart upload
      _mockS3Client.CompleteMultipartUploadAsync(Arg.Any<CompleteMultipartUploadRequest>(), Arg.Any<CancellationToken>())
        .Returns(new CompleteMultipartUploadResponse { ETag = expectedETag });

      // Act
      var result = await _provider.WriteAsync(data, path);

      // Assert
      Assert.Equal(path, result);
      
      await _mockS3Client.Received(1).InitiateMultipartUploadAsync(
        Arg.Is<InitiateMultipartUploadRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path),
        Arg.Any<CancellationToken>());

      // Should have uploaded multiple parts (60MB / 10MB per part = 6 parts)
      await _mockS3Client.Received(6).UploadPartAsync(
        Arg.Any<UploadPartRequest>(), 
        Arg.Any<CancellationToken>());

      await _mockS3Client.Received(1).CompleteMultipartUploadAsync(
        Arg.Is<CompleteMultipartUploadRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path &&
          r.UploadId == uploadId &&
          r.PartETags.Count == 6),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteAsync_MultipartUploadFailure_AbortsUpload()
    {
      // Arrange
      var largeData = new byte[60 * 1024 * 1024];
      var data = new MemoryStream(largeData);
      var path = "large-file.bin";
      var uploadId = "test-upload-id";

      _mockS3Client.InitiateMultipartUploadAsync(Arg.Any<InitiateMultipartUploadRequest>(), Arg.Any<CancellationToken>())
        .Returns(new InitiateMultipartUploadResponse { UploadId = uploadId });

      // Make upload part fail
      _mockS3Client.UploadPartAsync(Arg.Any<UploadPartRequest>(), Arg.Any<CancellationToken>())
        .ThrowsAsync(new AmazonS3Exception("Upload failed", ErrorType.Sender, "InternalError", "", HttpStatusCode.InternalServerError));

      _mockS3Client.AbortMultipartUploadAsync(Arg.Any<AbortMultipartUploadRequest>(), Arg.Any<CancellationToken>())
        .Returns(Task.FromResult(new AbortMultipartUploadResponse()));

      // Act & Assert
      await Assert.ThrowsAsync<StorageException>(() => _provider.WriteAsync(data, path));

      // Verify abort was called
      await _mockS3Client.Received(1).AbortMultipartUploadAsync(
        Arg.Is<AbortMultipartUploadRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path &&
          r.UploadId == uploadId),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReadAsync_ExistingFile_ReturnsStream()
    {
      // Arrange
      var path = "test-file.txt";
      var testData = "File content";
      var responseStream = new MemoryStream(Encoding.UTF8.GetBytes(testData));

      _mockS3Client.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>())
        .Returns(new GetObjectResponse 
        { 
          ResponseStream = responseStream,
          ContentLength = testData.Length 
        });

      // Act
      using var resultStream = await _provider.ReadAsync(path);
      using var reader = new StreamReader(resultStream);
      var content = await reader.ReadToEndAsync();

      // Assert
      Assert.Equal(testData, content);
      await _mockS3Client.Received(1).GetObjectAsync(
        Arg.Is<GetObjectRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReadAsync_NonExistentFile_ThrowsFileNotFoundException()
    {
      // Arrange
      var path = "non-existent.txt";

      _mockS3Client.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>())
        .ThrowsAsync(new AmazonS3Exception("Not Found", ErrorType.Sender, "NoSuchKey", "", HttpStatusCode.NotFound));

      // Act & Assert
      await Assert.ThrowsAsync<FileNotFoundException>(() => _provider.ReadAsync(path));
    }

    [Fact]
    public async Task ExistsAsync_ExistingFile_ReturnsTrue()
    {
      // Arrange
      var path = "existing-file.txt";

      _mockS3Client.GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>())
        .Returns(new GetObjectMetadataResponse());

      // Act
      var exists = await _provider.ExistsAsync(path);

      // Assert
      Assert.True(exists);
    }

    [Fact]
    public async Task ExistsAsync_NonExistentFile_ReturnsFalse()
    {
      // Arrange
      var path = "non-existent.txt";

      _mockS3Client.GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>())
        .ThrowsAsync(new AmazonS3Exception("Not Found", ErrorType.Sender, "NoSuchKey", "", HttpStatusCode.NotFound));

      // Act
      var exists = await _provider.ExistsAsync(path);

      // Assert
      Assert.False(exists);
    }

    [Fact]
    public async Task DeleteAsync_ExistingFile_DeletesSuccessfully()
    {
      // Arrange
      var path = "file-to-delete.txt";

      _mockS3Client.DeleteObjectAsync(Arg.Any<DeleteObjectRequest>(), Arg.Any<CancellationToken>())
        .Returns(new DeleteObjectResponse());

      // Act
      await _provider.DeleteAsync(path);

      // Assert
      await _mockS3Client.Received(1).DeleteObjectAsync(
        Arg.Is<DeleteObjectRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CheckHealthAsync_SuccessfulListOperation_ReturnsTrue()
    {
      // Arrange
      _mockS3Client.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
        .Returns(new ListObjectsV2Response());

      // Act
      var isHealthy = await _provider.CheckHealthAsync();

      // Assert
      Assert.True(isHealthy);
      await _mockS3Client.Received(1).ListObjectsV2Async(
        Arg.Is<ListObjectsV2Request>(r => 
          r.BucketName == _options.BucketName &&
          r.MaxKeys == 1),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CheckHealthAsync_FailedListOperation_ReturnsFalse()
    {
      // Arrange
      _mockS3Client.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
        .ThrowsAsync(new AmazonS3Exception("Access Denied"));

      // Act
      var isHealthy = await _provider.CheckHealthAsync();

      // Assert
      Assert.False(isHealthy);
    }

    [Fact]
    public async Task GetMetadataAsync_ExistingFile_ReturnsMetadata()
    {
      // Arrange
      var path = "metadata-test.txt";
      var lastModified = DateTimeOffset.UtcNow;
      var contentLength = 1024L;
      var etag = "\"abc123\"";

      var response = new GetObjectMetadataResponse();
      response.ContentLength = contentLength;
      response.ETag = etag;
      response.LastModified = lastModified.UtcDateTime;
      response.Headers.ContentType = "text/plain";
      response.ServerSideEncryptionMethod = ServerSideEncryptionMethod.AES256;
      response.StorageClass = S3StorageClass.Standard;

      _mockS3Client.GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>())
        .Returns(response);

      // Act
      var metadata = await _provider.GetMetadataAsync(path);

      // Assert
      Assert.NotNull(metadata);
      Assert.Equal(contentLength.ToString(), metadata["Size"]);
      Assert.Equal(etag, metadata["ETag"]);
      Assert.Equal("text/plain", metadata["ContentType"]);
      Assert.Equal("S3", metadata["Provider"]);
      Assert.Equal("AES256", metadata["ServerSideEncryption"]);
      Assert.Equal("STANDARD", metadata["StorageClass"]);
      Assert.Contains("LastModified", metadata);
    }

    [Fact]
    public async Task GetMetadataAsync_NonExistentFile_ThrowsFileNotFoundException()
    {
      // Arrange
      var path = "non-existent.txt";

      _mockS3Client.GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>())
        .ThrowsAsync(new AmazonS3Exception("Not Found", ErrorType.Sender, "NoSuchKey", "", HttpStatusCode.NotFound));

      // Act & Assert
      await Assert.ThrowsAsync<FileNotFoundException>(() => _provider.GetMetadataAsync(path));
    }

    [Fact]
    public async Task ListAsync_WithFiles_ReturnsFileList()
    {
      // Arrange
      var prefix = "test-folder/";
      var objects = new[]
      {
        new S3Object { Key = "test-folder/file1.txt" },
        new S3Object { Key = "test-folder/file2.txt" },
        new S3Object { Key = "test-folder/subfolder/file3.txt" }
      };

      _mockS3Client.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
        .Returns(new ListObjectsV2Response 
        { 
          S3Objects = objects.ToList(),
          NextContinuationToken = null
        });

      // Act
      var result = await _provider.ListAsync(prefix);

      // Assert
      Assert.NotNull(result);
      Assert.Equal(3, result.Count);
      Assert.Contains("test-folder/file1.txt", result);
      Assert.Contains("test-folder/file2.txt", result);
      Assert.Contains("test-folder/subfolder/file3.txt", result);
    }

    [Fact]
    public async Task ListAsync_WithPagination_ReturnsAllFiles()
    {
      // Arrange
      var prefix = "paginated/";
      var firstPage = new[]
      {
        new S3Object { Key = "paginated/file1.txt" },
        new S3Object { Key = "paginated/file2.txt" }
      };
      var secondPage = new[]
      {
        new S3Object { Key = "paginated/file3.txt" },
        new S3Object { Key = "paginated/file4.txt" }
      };

      _mockS3Client.ListObjectsV2Async(
        Arg.Is<ListObjectsV2Request>(r => r.ContinuationToken == null), 
        Arg.Any<CancellationToken>())
        .Returns(new ListObjectsV2Response 
        { 
          S3Objects = firstPage.ToList(),
          NextContinuationToken = "page2-token"
        });

      _mockS3Client.ListObjectsV2Async(
        Arg.Is<ListObjectsV2Request>(r => r.ContinuationToken == "page2-token"), 
        Arg.Any<CancellationToken>())
        .Returns(new ListObjectsV2Response 
        { 
          S3Objects = secondPage.ToList(),
          NextContinuationToken = null
        });

      // Act
      var result = await _provider.ListAsync(prefix);

      // Assert
      Assert.NotNull(result);
      Assert.Equal(4, result.Count);
      Assert.Contains("paginated/file1.txt", result);
      Assert.Contains("paginated/file2.txt", result);
      Assert.Contains("paginated/file3.txt", result);
      Assert.Contains("paginated/file4.txt", result);
    }

    [Fact]
    public async Task GeneratePresignedUrlAsync_ValidRequest_ReturnsUrl()
    {
      // Arrange
      var path = "presigned-test.txt";
      var expiration = TimeSpan.FromHours(1);
      var expectedUrl = "https://test-bucket.s3.amazonaws.com/presigned-test.txt?signed-params";

      _mockS3Client.GetPreSignedURLAsync(Arg.Any<GetPreSignedUrlRequest>())
        .Returns(expectedUrl);

      // Act
      var url = await _provider.GeneratePresignedUrlAsync(path, expiration);

      // Assert
      Assert.Equal(expectedUrl, url);
      await _mockS3Client.Received(1).GetPreSignedURLAsync(
        Arg.Is<GetPreSignedUrlRequest>(r => 
          r.BucketName == _options.BucketName &&
          r.Key == path &&
          r.Verb == HttpVerb.GET));
    }

    [Fact]
    public async Task RetryLogic_TransientError_RetriesOperation()
    {
      // Arrange
      var path = "retry-test.txt";
      var callCount = 0;

      _mockS3Client.GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>())
        .Returns(callInfo =>
        {
          callCount++;
          if (callCount < 3)
          {
            throw new AmazonS3Exception("Service Unavailable", ErrorType.Receiver, 
              "ServiceUnavailable", "", HttpStatusCode.ServiceUnavailable);
          }
          return Task.FromResult(new GetObjectMetadataResponse());
        });

      // Act
      var exists = await _provider.ExistsAsync(path);

      // Assert
      Assert.True(exists);
      Assert.Equal(3, callCount); // Should have retried twice before succeeding
    }

    [Fact]
    public async Task RetryLogic_NonRetriableError_FailsImmediately()
    {
      // Arrange
      var path = "non-retriable.txt";

      _mockS3Client.GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>())
        .ThrowsAsync(new AmazonS3Exception("Access Denied", ErrorType.Sender, 
          "AccessDenied", "", HttpStatusCode.Forbidden));

      // Act & Assert
      await Assert.ThrowsAsync<StorageException>(() => _provider.ExistsAsync(path));

      // Should have been called only once (no retries for non-retriable errors)
      await _mockS3Client.Received(1).GetObjectMetadataAsync(_options.BucketName, path, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(".parquet", "application/octet-stream")]
    [InlineData(".json", "application/json")]
    [InlineData(".txt", "text/plain")]
    [InlineData(".csv", "text/csv")]
    [InlineData(".unknown", "application/octet-stream")]
    public async Task WriteAsync_SetsCorrectContentType(string extension, string expectedContentType)
    {
      // Arrange
      var data = new MemoryStream(Encoding.UTF8.GetBytes("test"));
      var path = $"test{extension}";

      _mockS3Client.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
        .Returns(new PutObjectResponse());

      // Act
      await _provider.WriteAsync(data, path);

      // Assert
      await _mockS3Client.Received(1).PutObjectAsync(
        Arg.Is<PutObjectRequest>(r => r.ContentType == expectedContentType),
        Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteAsync_WithCustomMetadata_IncludesMetadataInRequest()
    {
      // Arrange
      var optionsWithMetadata = new S3StorageOptions
      {
        BucketName = "test-bucket",
        Region = "us-east-1",
        AdditionalProperties = new Dictionary<string, string>
        {
          ["Metadata.CustomKey1"] = "CustomValue1",
          ["Metadata.CustomKey2"] = "CustomValue2",
          ["ServerSideEncryption"] = "KMS"
        }
      };

      var providerWithMetadata = new S3StorageProvider(_mockS3Client, optionsWithMetadata, _logger);
      
      var data = new MemoryStream(Encoding.UTF8.GetBytes("test"));
      var path = "metadata-test.txt";

      _mockS3Client.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
        .Returns(new PutObjectResponse());

      // Act
      await providerWithMetadata.WriteAsync(data, path);

      // Assert
      await _mockS3Client.Received(1).PutObjectAsync(
        Arg.Is<PutObjectRequest>(r => 
          r.ServerSideEncryptionMethod == ServerSideEncryptionMethod.AWSKMS &&
          r.Metadata["CustomKey1"] == "CustomValue1" &&
          r.Metadata["CustomKey2"] == "CustomValue2"),
        Arg.Any<CancellationToken>());
    }
  }
}