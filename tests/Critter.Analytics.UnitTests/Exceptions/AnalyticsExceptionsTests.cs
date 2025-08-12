using System;
using System.Net.Http;
using System.Net.Sockets;
using Xunit;
using Critter.Analytics.Core.Exceptions;

namespace Critter.Analytics.UnitTests.Exceptions;

public class AnalyticsExceptionsTests
{
  [Fact]
  public void DatabaseException_HasCorrectCategoryAndTransience()
  {
    // Arrange & Act
    var ex = new DatabaseException("Test error", "DB_TEST", isTransient: true);
    
    // Assert
    Assert.Equal(ExportErrorCategory.Database, ex.Category);
    Assert.True(ex.IsTransient);
    Assert.Equal("DB_TEST", ex.ErrorCode);
  }
  
  [Fact]
  public void DatabaseConnectionException_IsAlwaysTransient()
  {
    // Arrange & Act
    var ex = new DatabaseConnectionException("Connection failed");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Database, ex.Category);
    Assert.True(ex.IsTransient);
    Assert.Equal("DB_CONNECTION_FAILED", ex.ErrorCode);
  }
  
  [Fact]
  public void DatabaseDeadlockException_IsAlwaysTransient()
  {
    // Arrange & Act
    var ex = new DatabaseDeadlockException("Deadlock detected");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Database, ex.Category);
    Assert.True(ex.IsTransient);
    Assert.Equal("DB_DEADLOCK", ex.ErrorCode);
  }
  
  [Fact]
  public void DatabaseTimeoutException_IncludesTimeoutInContext()
  {
    // Arrange
    var timeout = TimeSpan.FromSeconds(30);
    
    // Act
    var ex = new DatabaseTimeoutException("Query timeout", timeout);
    
    // Assert
    Assert.Equal(ExportErrorCategory.Database, ex.Category);
    Assert.True(ex.IsTransient);
    Assert.Equal("DB_TIMEOUT", ex.ErrorCode);
    Assert.Equal(timeout, ex.Timeout);
    Assert.Contains("timeout_seconds", ex.Context.Keys);
    Assert.Equal(30.0, ex.Context["timeout_seconds"]);
  }
  
  [Fact]
  public void StorageAccessDeniedException_IsNotTransient()
  {
    // Arrange & Act
    var ex = new StorageAccessDeniedException("Access denied", "/path/to/file");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Storage, ex.Category);
    Assert.False(ex.IsTransient); // Not transient - needs permission fix
    Assert.Equal("STORAGE_ACCESS_DENIED", ex.ErrorCode);
    Assert.Equal("/path/to/file", ex.ResourcePath);
  }
  
  [Fact]
  public void StorageQuotaExceededException_IncludesQuotaInfo()
  {
    // Arrange & Act
    var ex = new StorageQuotaExceededException("Quota exceeded", 1000000, 1200000);
    
    // Assert
    Assert.Equal(ExportErrorCategory.Storage, ex.Category);
    Assert.False(ex.IsTransient); // Not transient - needs quota increase
    Assert.Equal("STORAGE_QUOTA_EXCEEDED", ex.ErrorCode);
    Assert.Equal(1000000, ex.QuotaBytes);
    Assert.Equal(1200000, ex.UsedBytes);
  }
  
  [Fact]
  public void NetworkException_IsAlwaysTransient()
  {
    // Arrange & Act
    var ex = new NetworkException("Network error");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Network, ex.Category);
    Assert.True(ex.IsTransient);
    Assert.Equal("NETWORK_ERROR", ex.ErrorCode);
  }
  
  [Fact]
  public void ConfigurationException_IsNeverTransient()
  {
    // Arrange & Act
    var ex = new ConfigurationException("Config error", "SomeKey");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Configuration, ex.Category);
    Assert.False(ex.IsTransient); // Configuration errors need manual fix
    Assert.Equal("CONFIG_ERROR", ex.ErrorCode);
    Assert.Equal("SomeKey", ex.ConfigurationKey);
  }
  
  [Fact]
  public void InvalidConfigurationException_IncludesValueAndFormat()
  {
    // Arrange & Act
    var ex = new InvalidConfigurationException(
      "Invalid value",
      "BufferSize",
      -1,
      "positive integer");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Configuration, ex.Category);
    Assert.False(ex.IsTransient);
    Assert.Equal("CONFIG_INVALID_VALUE", ex.ErrorCode);
    Assert.Equal(-1, ex.InvalidValue);
    Assert.Equal("positive integer", ex.ExpectedFormat);
  }
  
  [Fact]
  public void AuthorizationException_IsNotTransient()
  {
    // Arrange & Act
    var ex = new AuthorizationException("Unauthorized", "resource", "write");
    
    // Assert
    Assert.Equal(ExportErrorCategory.Authorization, ex.Category);
    Assert.False(ex.IsTransient); // Auth errors need permission grant
    Assert.Equal("AUTH_FAILED", ex.ErrorCode);
    Assert.Equal("resource", ex.Resource);
    Assert.Equal("write", ex.RequiredPermission);
  }
  
  [Fact]
  public void CircuitBreakerException_IncludesRetryInfo()
  {
    // Arrange
    var retryAfter = TimeSpan.FromMinutes(5);
    
    // Act
    var ex = new CircuitBreakerException(
      "Circuit open",
      "ExportCircuit",
      10,
      retryAfter);
    
    // Assert
    Assert.Equal(ExportErrorCategory.CircuitBreaker, ex.Category);
    Assert.True(ex.IsTransient); // Will eventually close
    Assert.Equal("CIRCUIT_BREAKER_OPEN", ex.ErrorCode);
    Assert.Equal("ExportCircuit", ex.CircuitName);
    Assert.Equal(10, ex.FailureCount);
    Assert.Equal(retryAfter, ex.RetryAfter);
  }
  
  [Fact]
  public void PartialExportException_IncludesComponentDetails()
  {
    // Arrange
    var failedComponents = new List<string> { "Component1", "Component2" };
    
    // Act
    var ex = new PartialExportException(
      "Partial failure",
      "FullExport",
      3,
      2,
      failedComponents,
      DateTime.Today);
    
    // Assert
    Assert.Equal(ExportErrorCategory.PartialFailure, ex.Category);
    Assert.True(ex.IsTransient);
    Assert.Equal("EXPORT_FAILED", ex.ErrorCode);
    Assert.Equal(3, ex.SuccessfulComponents);
    Assert.Equal(2, ex.FailedComponents);
    Assert.Equal(failedComponents, ex.FailedComponentNames);
  }
  
  [Fact]
  public void WithContext_AddsContextualInformation()
  {
    // Arrange
    var ex = new DatabaseException("Test error", "DB_TEST");
    
    // Act
    ex.WithContext("table", "orders")
      .WithContext("row_count", 1000);
    
    // Assert
    Assert.Contains("table", ex.Context.Keys);
    Assert.Equal("orders", ex.Context["table"]);
    Assert.Contains("row_count", ex.Context.Keys);
    Assert.Equal(1000, ex.Context["row_count"]);
  }
  
  [Fact]
  public void ExceptionWrapper_WrapsTimeoutException()
  {
    // Arrange
    var innerEx = new TimeoutException("Operation timed out");
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx, "test-context");
    
    // Assert
    Assert.IsType<NetworkTimeoutException>(wrapped);
    Assert.Equal(ExportErrorCategory.Network, wrapped.Category);
    Assert.True(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_WrapsHttpRequestException()
  {
    // Arrange
    var innerEx = new HttpRequestException("Request failed");
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx, "test-context");
    
    // Assert
    Assert.IsType<NetworkException>(wrapped);
    Assert.Equal(ExportErrorCategory.Network, wrapped.Category);
    Assert.True(wrapped.IsTransient);
    Assert.Equal("HTTP_REQUEST_FAILED", wrapped.ErrorCode);
  }
  
  [Fact]
  public void ExceptionWrapper_WrapsSocketException()
  {
    // Arrange
    var innerEx = new SocketException();
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx, "test-endpoint");
    
    // Assert
    Assert.IsType<NetworkConnectivityException>(wrapped);
    Assert.Equal(ExportErrorCategory.Network, wrapped.Category);
    Assert.True(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_WrapsUnauthorizedAccessException()
  {
    // Arrange
    var innerEx = new UnauthorizedAccessException("Access denied");
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx, "test-resource");
    
    // Assert
    Assert.IsType<AuthorizationException>(wrapped);
    Assert.Equal(ExportErrorCategory.Authorization, wrapped.Category);
    Assert.False(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_WrapsOutOfMemoryException()
  {
    // Arrange
    var innerEx = new OutOfMemoryException("Out of memory");
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx);
    
    // Assert
    Assert.IsType<MemoryException>(wrapped);
    Assert.Equal(ExportErrorCategory.Memory, wrapped.Category);
    Assert.True(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_PreservesAnalyticsException()
  {
    // Arrange
    var originalEx = new DatabaseDeadlockException("Deadlock");
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(originalEx);
    
    // Assert
    Assert.Same(originalEx, wrapped); // Should return the same instance
  }
  
  [Fact]
  public void ExceptionWrapper_ClassifiesPostgresException()
  {
    // Arrange
    var innerEx = new Exception("Postgres connection failed") 
    { 
      Source = "Npgsql" 
    };
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx);
    
    // Assert
    Assert.IsType<DatabaseConnectionException>(wrapped);
    Assert.Equal(ExportErrorCategory.Database, wrapped.Category);
    Assert.True(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_ClassifiesDeadlockByMessage()
  {
    // Arrange
    var innerEx = new Exception("Database deadlock detected") 
    { 
      Source = "Npgsql" 
    };
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx);
    
    // Assert
    Assert.IsType<DatabaseDeadlockException>(wrapped);
    Assert.Equal(ExportErrorCategory.Database, wrapped.Category);
    Assert.True(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_ClassifiesStorageAccessDenied()
  {
    // Arrange
    var innerEx = new Exception("Access denied to S3 bucket") 
    { 
      Source = "AWSSDK.S3" 
    };
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx);
    
    // Assert
    Assert.IsType<StorageAccessDeniedException>(wrapped);
    Assert.Equal(ExportErrorCategory.Storage, wrapped.Category);
    Assert.False(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_ClassifiesStorageQuotaExceeded()
  {
    // Arrange
    var innerEx = new Exception("Storage quota exceeded") 
    { 
      Source = "Azure.Storage" 
    };
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx);
    
    // Assert
    Assert.IsType<StorageQuotaExceededException>(wrapped);
    Assert.Equal(ExportErrorCategory.Storage, wrapped.Category);
    Assert.False(wrapped.IsTransient);
  }
  
  [Fact]
  public void ExceptionWrapper_DefaultsToExportException()
  {
    // Arrange
    var innerEx = new Exception("Unknown error");
    
    // Act
    var wrapped = ExceptionWrapper.WrapException(innerEx, "test-export");
    
    // Assert
    Assert.IsType<ExportException>(wrapped);
    Assert.Equal(ExportErrorCategory.Unknown, wrapped.Category);
    Assert.True(wrapped.IsTransient); // Default to transient for unknown
    Assert.Equal("test-export", ((ExportException)wrapped).ExportType);
  }
}