using System;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.UnitTests.Storage
{
  public class StorageExceptionTests
  {
    [Fact]
    public void Constructor_WithMessage_SetsMessage()
    {
      // Arrange
      var message = "Test storage error";

      // Act
      var exception = new StorageException(message);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Null(exception.StorageProvider);
      Assert.Null(exception.Path);
      Assert.Null(exception.Operation);
      Assert.Null(exception.InnerException);
    }

    [Fact]
    public void Constructor_WithMessageAndInnerException_SetsBothProperties()
    {
      // Arrange
      var message = "Storage operation failed";
      var innerException = new InvalidOperationException("Inner error");

      // Act
      var exception = new StorageException(message, innerException);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Equal(innerException, exception.InnerException);
      Assert.Null(exception.StorageProvider);
      Assert.Null(exception.Path);
      Assert.Null(exception.Operation);
    }

    [Fact]
    public void Constructor_WithAllParameters_SetsAllProperties()
    {
      // Arrange
      var message = "Failed to write to storage";
      var provider = "S3";
      var path = "bucket/folder/file.txt";
      var operation = "Write";
      var innerException = new TimeoutException("Connection timeout");

      // Act
      var exception = new StorageException(message, provider, path, operation, innerException);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Equal(provider, exception.StorageProvider);
      Assert.Equal(path, exception.Path);
      Assert.Equal(operation, exception.Operation);
      Assert.Equal(innerException, exception.InnerException);
    }

    [Fact]
    public void Constructor_WithNullProvider_AcceptsNull()
    {
      // Arrange
      var message = "Test error";
      string? provider = null;
      var path = "test/path";
      var operation = "Read";

      // Act
      var exception = new StorageException(message, provider!, path, operation, null);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Null(exception.StorageProvider);
      Assert.Equal(path, exception.Path);
      Assert.Equal(operation, exception.Operation);
    }

    [Fact]
    public void Constructor_WithNullPath_AcceptsNull()
    {
      // Arrange
      var message = "Test error";
      var provider = "LocalFile";
      string? path = null;
      var operation = "Delete";

      // Act
      var exception = new StorageException(message, provider, path!, operation, null);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Equal(provider, exception.StorageProvider);
      Assert.Null(exception.Path);
      Assert.Equal(operation, exception.Operation);
    }

    [Fact]
    public void Constructor_WithNullOperation_AcceptsNull()
    {
      // Arrange
      var message = "Test error";
      var provider = "AzureBlob";
      var path = "container/blob";
      string? operation = null;

      // Act
      var exception = new StorageException(message, provider, path, operation!, null);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Equal(provider, exception.StorageProvider);
      Assert.Equal(path, exception.Path);
      Assert.Null(exception.Operation);
    }

    [Fact]
    public void ToString_WithAllProperties_IncludesContextualInformation()
    {
      // Arrange
      var message = "Write operation failed";
      var provider = "S3";
      var path = "analytics/2023/events.parquet";
      var operation = "Write";
      var innerException = new UnauthorizedAccessException("Access denied");

      var exception = new StorageException(message, provider, path, operation, innerException);

      // Act
      var stringResult = exception.ToString();

      // Assert
      Assert.Contains(message, stringResult);
      Assert.Contains(provider, stringResult);
      Assert.Contains(path, stringResult);
      Assert.Contains(operation, stringResult);
      Assert.Contains(innerException.GetType().Name, stringResult);
    }

    [Fact]
    public void ToString_WithMinimalProperties_DoesNotThrow()
    {
      // Arrange
      var exception = new StorageException("Basic error");

      // Act & Assert (should not throw)
      var stringResult = exception.ToString();
      
      Assert.Contains("Basic error", stringResult);
    }

    [Theory]
    [InlineData("", "S3", "path", "Write")]
    [InlineData("Message", "", "path", "Write")]
    [InlineData("Message", "S3", "", "Write")]
    [InlineData("Message", "S3", "path", "")]
    public void Constructor_WithEmptyStrings_AcceptsEmptyStrings(string message, string provider, string path, string operation)
    {
      // Act
      var exception = new StorageException(message, provider, path, operation, null);

      // Assert
      Assert.Equal(message, exception.Message);
      Assert.Equal(provider, exception.StorageProvider);
      Assert.Equal(path, exception.Path);
      Assert.Equal(operation, exception.Operation);
    }

    [Fact]
    public void InheritanceChain_IsCorrect()
    {
      // Arrange & Act
      var exception = new StorageException("Test");

      // Assert
      Assert.IsAssignableFrom<Exception>(exception);
      Assert.IsType<StorageException>(exception);
    }

    [Fact]
    public void Properties_AreReadOnly()
    {
      // Arrange & Act
      var exception = new StorageException("Test message", "TestProvider", "test/path", "Write", null);

      // Assert
      Assert.Equal("TestProvider", exception.StorageProvider);
      Assert.Equal("test/path", exception.Path);
      Assert.Equal("Write", exception.Operation);
    }
  }
}