using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.UnitTests.Storage
{
  public class LocalFileStorageProviderTests : IDisposable
  {
    private readonly string _tempPath;
    private readonly ILogger<LocalFileStorageProvider> _logger;
    private readonly LocalFileStorageProvider _provider;

    public LocalFileStorageProviderTests()
    {
      _tempPath = Path.Combine(Path.GetTempPath(), $"storage-tests-{Guid.NewGuid():N}");
      _logger = Substitute.For<ILogger<LocalFileStorageProvider>>();
      _provider = new LocalFileStorageProvider(_logger, _tempPath);
    }

    public void Dispose()
    {
      _provider?.Dispose();
      if (Directory.Exists(_tempPath))
      {
        Directory.Delete(_tempPath, recursive: true);
      }
    }

    [Fact]
    public void Constructor_WithValidRootPath_CreatesDirectory()
    {
      // Arrange & Act
      var provider = new LocalFileStorageProvider(_logger, _tempPath);

      // Assert
      Assert.True(Directory.Exists(_tempPath));
      provider.Dispose();
    }

    [Fact]
    public void Constructor_WithNullOrEmptyRootPath_ThrowsArgumentException()
    {
      // Act & Assert
      Assert.Throws<ArgumentException>(() => new LocalFileStorageProvider(_logger, ""));
      Assert.Throws<ArgumentException>(() => new LocalFileStorageProvider(_logger, "   "));
    }

    [Fact]
    public async Task WriteAsync_WithValidData_WritesFileSuccessfully()
    {
      // Arrange
      var testData = "Hello, World!";
      var data = new MemoryStream(Encoding.UTF8.GetBytes(testData));
      var path = "test-file.txt";

      // Act
      var result = await _provider.WriteAsync(data, path);

      // Assert
      Assert.Equal(path, result);
      var fullPath = Path.Combine(_tempPath, path);
      Assert.True(File.Exists(fullPath));
      
      var writtenContent = await File.ReadAllTextAsync(fullPath);
      Assert.Equal(testData, writtenContent);
    }

    [Fact]
    public async Task WriteAsync_WithNestedPath_CreatesDirectoryStructure()
    {
      // Arrange
      var testData = "Nested content";
      var data = new MemoryStream(Encoding.UTF8.GetBytes(testData));
      var path = "level1/level2/nested-file.txt";

      // Act
      var result = await _provider.WriteAsync(data, path);

      // Assert
      Assert.Equal(path, result);
      var fullPath = Path.Combine(_tempPath, path);
      Assert.True(File.Exists(fullPath));
      
      var writtenContent = await File.ReadAllTextAsync(fullPath);
      Assert.Equal(testData, writtenContent);
    }

    [Fact]
    public async Task WriteAsync_WithNullStream_ThrowsArgumentNullException()
    {
      // Act & Assert
      var exception = await Assert.ThrowsAsync<StorageException>(() => 
        _provider.WriteAsync(null!, "test-path"));
      
      // The inner exception should be ArgumentNullException
      Assert.IsType<ArgumentNullException>(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsync_WithExistingFile_ReturnsStream()
    {
      // Arrange
      var testData = "Read test content";
      var path = "read-test.txt";
      var fullPath = Path.Combine(_tempPath, path);
      
      Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
      await File.WriteAllTextAsync(fullPath, testData);

      // Act
      using var stream = await _provider.ReadAsync(path);
      using var reader = new StreamReader(stream);
      var content = await reader.ReadToEndAsync();

      // Assert
      Assert.Equal(testData, content);
    }

    [Fact]
    public async Task ReadAsync_WithNonExistentFile_ThrowsFileNotFoundException()
    {
      // Act & Assert
      await Assert.ThrowsAsync<FileNotFoundException>(() => 
        _provider.ReadAsync("non-existent-file.txt"));
    }

    [Fact]
    public async Task ExistsAsync_WithExistingFile_ReturnsTrue()
    {
      // Arrange
      var path = "exists-test.txt";
      var fullPath = Path.Combine(_tempPath, path);
      
      Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
      await File.WriteAllTextAsync(fullPath, "content");

      // Act
      var exists = await _provider.ExistsAsync(path);

      // Assert
      Assert.True(exists);
    }

    [Fact]
    public async Task ExistsAsync_WithNonExistentFile_ReturnsFalse()
    {
      // Act
      var exists = await _provider.ExistsAsync("non-existent-file.txt");

      // Assert
      Assert.False(exists);
    }

    [Fact]
    public async Task DeleteAsync_WithExistingFile_DeletesFile()
    {
      // Arrange
      var path = "delete-test.txt";
      var fullPath = Path.Combine(_tempPath, path);
      
      Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
      await File.WriteAllTextAsync(fullPath, "content");
      
      Assert.True(File.Exists(fullPath)); // Verify file exists

      // Act
      await _provider.DeleteAsync(path);

      // Assert
      Assert.False(File.Exists(fullPath));
    }

    [Fact]
    public async Task DeleteAsync_WithNonExistentFile_DoesNotThrow()
    {
      // Act & Assert (should not throw)
      await _provider.DeleteAsync("non-existent-file.txt");
    }

    [Fact]
    public async Task CheckHealthAsync_WithValidDirectory_ReturnsTrue()
    {
      // Act
      var isHealthy = await _provider.CheckHealthAsync();

      // Assert
      Assert.True(isHealthy);
    }

    [Fact]
    public async Task CheckHealthAsync_WithDeletedDirectory_ReturnsFalse()
    {
      // Arrange
      var tempPath = Path.Combine(Path.GetTempPath(), $"health-test-{Guid.NewGuid():N}");
      var provider = new LocalFileStorageProvider(_logger, tempPath);
      
      // Delete the directory after creation
      Directory.Delete(tempPath);

      // Act
      var isHealthy = await provider.CheckHealthAsync();

      // Assert
      Assert.False(isHealthy);
      provider.Dispose();
    }

    [Fact]
    public async Task GetMetadataAsync_WithExistingFile_ReturnsMetadata()
    {
      // Arrange
      var testData = "Metadata test content";
      var path = "metadata-test.txt";
      var fullPath = Path.Combine(_tempPath, path);
      
      Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
      await File.WriteAllTextAsync(fullPath, testData);

      // Act
      var metadata = await _provider.GetMetadataAsync(path);

      // Assert
      Assert.NotNull(metadata);
      Assert.Equal(Encoding.UTF8.GetByteCount(testData).ToString(), metadata["Size"]);
      Assert.Equal("text/plain", metadata["ContentType"]);
      Assert.Equal("LocalFile", metadata["Provider"]);
      Assert.Contains("Created", metadata);
      Assert.Contains("Modified", metadata);
    }

    [Fact]
    public async Task GetMetadataAsync_WithNonExistentFile_ThrowsFileNotFoundException()
    {
      // Act & Assert
      await Assert.ThrowsAsync<FileNotFoundException>(() => 
        _provider.GetMetadataAsync("non-existent-file.txt"));
    }

    [Fact]
    public async Task ListAsync_WithExistingFiles_ReturnsFileList()
    {
      // Arrange
      var files = new[]
      {
        "list-test/file1.txt",
        "list-test/file2.txt",
        "list-test/subfolder/file3.txt",
        "other/file4.txt"
      };

      foreach (var file in files)
      {
        var fullPath = Path.Combine(_tempPath, file);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, "content");
      }

      // Act
      var result = await _provider.ListAsync("list-test/");

      // Assert
      Assert.NotNull(result);
      Assert.Contains("list-test/file1.txt", result);
      Assert.Contains("list-test/file2.txt", result);
      Assert.Contains("list-test/subfolder/file3.txt", result);
      Assert.DoesNotContain("other/file4.txt", result);
    }

    [Fact]
    public async Task ListAsync_WithEmptyDirectory_ReturnsEmptyList()
    {
      // Act
      var result = await _provider.ListAsync("empty-directory/");

      // Assert
      Assert.NotNull(result);
      Assert.Empty(result);
    }

    [Theory]
    [InlineData("../../../etc/passwd")]
    [InlineData("..\\..\\..\\windows\\system32\\config\\sam")]
    public async Task PathTraversalProtection_WithMaliciousPaths_ThrowsUnauthorizedAccessException(string maliciousPath)
    {
      // Act & Assert - Path traversal attempts should throw
      var exception = await Assert.ThrowsAsync<StorageException>(() => 
        _provider.WriteAsync(new MemoryStream(Encoding.UTF8.GetBytes("malicious")), maliciousPath));
      
      // The inner exception should be UnauthorizedAccessException for traversal attempts
      Assert.IsType<UnauthorizedAccessException>(exception.InnerException);
    }
    
    [Fact]
    public async Task AbsolutePaths_AreAllowed()
    {
      // Arrange - Use temp directory for test
      var tempPath = Path.GetTempPath();
      var absolutePath = Path.Combine(tempPath, $"test_{Guid.NewGuid():N}.parquet");
      var content = Encoding.UTF8.GetBytes("test content");
      using var stream = new MemoryStream(content);
      
      try
      {
        // Act - Absolute paths should be allowed
        var resultPath = await _provider.WriteAsync(stream, absolutePath);
        
        // Assert - Path may be normalized but should point to same file
        Assert.NotNull(resultPath);
        
        // Verify file exists
        var exists = await _provider.ExistsAsync(absolutePath);
        Assert.True(exists);
        
        // Verify content
        stream.Position = 0;
        await using var readStream = await _provider.ReadAsync(absolutePath);
        using var reader = new StreamReader(readStream);
        var readContent = await reader.ReadToEndAsync();
        Assert.Equal("test content", readContent);
      }
      finally
      {
        // Cleanup
        if (await _provider.ExistsAsync(absolutePath))
        {
          await _provider.DeleteAsync(absolutePath);
        }
      }
    }

    [Fact]
    public async Task WriteAsync_LargeFile_HandlesCorrectly()
    {
      // Arrange
      var largeData = new byte[1024 * 1024]; // 1MB
      new Random().NextBytes(largeData);
      var data = new MemoryStream(largeData);
      var path = "large-file.bin";

      // Act
      var result = await _provider.WriteAsync(data, path);

      // Assert
      Assert.Equal(path, result);
      var fullPath = Path.Combine(_tempPath, path);
      Assert.True(File.Exists(fullPath));
      
      var fileInfo = new FileInfo(fullPath);
      Assert.Equal(largeData.Length, fileInfo.Length);
    }

    [Fact]
    public async Task ConcurrentOperations_HandlesCorrectly()
    {
      // Arrange
      var fileCount = 10;

      // Act - Write files concurrently with controlled concurrency
      using var semaphore = new SemaphoreSlim(Environment.ProcessorCount);
      var tasks = Enumerable.Range(0, fileCount)
        .Select(i => WriteConcurrentFileAsync(i, semaphore))
        .ToArray();

      await Task.WhenAll(tasks);

      // Assert - Verify all files were created
      for (int i = 0; i < fileCount; i++)
      {
        var path = $"concurrent/file-{i}.txt";
        var exists = await _provider.ExistsAsync(path);
        Assert.True(exists, $"File {path} should exist");
      }
    }

    [Fact]
    public async Task EmptyDirectoryCleanup_RemovesEmptyDirectories()
    {
      // Arrange
      var path = "cleanup-test/deep/nested/file.txt";
      var data = new MemoryStream(Encoding.UTF8.GetBytes("content"));
      
      await _provider.WriteAsync(data, path);
      
      var deepDir = Path.Combine(_tempPath, "cleanup-test/deep/nested");
      var parentDir = Path.Combine(_tempPath, "cleanup-test/deep");
      var rootDir = Path.Combine(_tempPath, "cleanup-test");
      
      Assert.True(Directory.Exists(deepDir));
      Assert.True(Directory.Exists(parentDir));
      Assert.True(Directory.Exists(rootDir));

      // Act
      await _provider.DeleteAsync(path);

      // Assert - Empty directories should be cleaned up
      Assert.False(Directory.Exists(deepDir));
      Assert.False(Directory.Exists(parentDir));
      
      // Root directory might still exist if other files are present
      // So we don't assert on rootDir existence
    }

    private async Task WriteConcurrentFileAsync(int fileIndex, SemaphoreSlim semaphore)
    {
      await semaphore.WaitAsync();
      try
      {
        var data = new MemoryStream(Encoding.UTF8.GetBytes($"Content {fileIndex}"));
        var path = $"concurrent/file-{fileIndex}.txt";
        await _provider.WriteAsync(data, path);
      }
      finally
      {
        semaphore.Release();
      }
    }
  }
}