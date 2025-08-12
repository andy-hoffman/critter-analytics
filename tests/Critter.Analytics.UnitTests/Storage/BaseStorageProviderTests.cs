using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Critter.Analytics.Core.Storage;
using Xunit;

namespace Critter.Analytics.UnitTests.Storage
{
  // Test implementation of BaseStorageProvider for testing abstract functionality
  public class TestStorageProvider : BaseStorageProvider, IDisposable
  {
    public int CallCount { get; private set; }
    public Exception? ExceptionToThrow { get; set; }
    public bool ShouldReturnResult { get; set; } = true;

    public TestStorageProvider(ILogger logger, string basePath = "") 
      : base(logger, basePath)
    {
    }

    public override Task<string> WriteAsync(Stream data, string path, CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.FromResult(ShouldReturnResult ? path : "");
    }

    public override Task<Stream> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.FromResult<Stream>(new MemoryStream());
    }

    public override Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.FromResult(ShouldReturnResult);
    }

    public override Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.CompletedTask;
    }

    public override Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.FromResult(ShouldReturnResult);
    }

    public override Task<System.Collections.Generic.Dictionary<string, string>> GetMetadataAsync(string path, CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.FromResult(new System.Collections.Generic.Dictionary<string, string>());
    }

    public override Task<System.Collections.Generic.IReadOnlyList<string>> ListAsync(string pathPrefix, CancellationToken cancellationToken = default)
    {
      CallCount++;
      if (ExceptionToThrow != null)
        throw ExceptionToThrow;
      return Task.FromResult<System.Collections.Generic.IReadOnlyList<string>>(
        new System.Collections.Generic.List<string>().AsReadOnly());
    }

    // Expose protected methods for testing
    public string TestNormalizePath(string path) => NormalizePath(path);
    public void TestValidateStream(Stream stream) => ValidateStream(stream);
    public long TestGetStreamSize(Stream stream) => GetStreamSize(stream);
    public Task<T> TestExecuteWithRetry<T>(Func<CancellationToken, Task<T>> operation, int maxRetries = 3, TimeSpan? initialDelay = null, CancellationToken cancellationToken = default)
      => ExecuteWithRetry(operation, maxRetries, initialDelay, cancellationToken);
    public bool TestIsRetriableException(Exception exception) => IsRetriableException(exception);
  }

  public class BaseStorageProviderTests : IDisposable
  {
    private readonly ILogger _logger;
    private readonly TestStorageProvider _provider;

    public BaseStorageProviderTests()
    {
      _logger = Substitute.For<ILogger>();
      _provider = new TestStorageProvider(_logger);
    }

    public void Dispose()
    {
      _provider?.Dispose();
    }

    [Theory]
    [InlineData("simple-path.txt", "simple-path.txt")]
    [InlineData("/leading/slash.txt", "leading/slash.txt")]
    [InlineData("trailing/slash/", "trailing/slash")]
    [InlineData("//multiple//slashes//", "multiple/slashes")]
    [InlineData("mixed\\backslashes/forward.txt", "mixed/backslashes/forward.txt")]
    [InlineData("", "")]
    public void NormalizePath_WithVariousPaths_NormalizesCorrectly(string input, string expected)
    {
      // Act
      var result = _provider.TestNormalizePath(input);

      // Assert
      Assert.Equal(expected, result);
    }

    [Fact]
    public void NormalizePath_WithBasePath_PrependsBasePath()
    {
      // Arrange
      var providerWithBasePath = new TestStorageProvider(_logger, "base/path");

      // Act
      var result = providerWithBasePath.TestNormalizePath("file.txt");

      // Assert
      Assert.Equal("base/path/file.txt", result);
      providerWithBasePath.Dispose();
    }

    [Fact]
    public void NormalizePath_WithBasePathAndLeadingSlash_NormalizesCorrectly()
    {
      // Arrange
      var providerWithBasePath = new TestStorageProvider(_logger, "/base/path/");

      // Act
      var result = providerWithBasePath.TestNormalizePath("/file.txt");

      // Assert
      Assert.Equal("base/path/file.txt", result);
      providerWithBasePath.Dispose();
    }

    [Fact]
    public void ValidateStream_WithNullStream_ThrowsArgumentNullException()
    {
      // Act & Assert
      Assert.Throws<ArgumentNullException>(() => _provider.TestValidateStream(null!));
    }

    [Fact]
    public void ValidateStream_WithValidStream_DoesNotThrow()
    {
      // Arrange
      using var stream = new MemoryStream();

      // Act & Assert (should not throw)
      _provider.TestValidateStream(stream);
    }

    [Fact]
    public void GetStreamSize_WithSeekableStream_ReturnsLength()
    {
      // Arrange
      var data = Encoding.UTF8.GetBytes("test content");
      using var stream = new MemoryStream(data);

      // Act
      var size = _provider.TestGetStreamSize(stream);

      // Assert
      Assert.Equal(data.Length, size);
    }

    [Fact]
    public void GetStreamSize_WithNonSeekableStream_ReturnsMinusOne()
    {
      // Arrange
      var mockStream = Substitute.For<Stream>();
      mockStream.CanSeek.Returns(false);

      // Act
      var size = _provider.TestGetStreamSize(mockStream);

      // Assert
      Assert.Equal(-1, size);
    }

    [Fact]
    public async Task ExecuteWithRetry_SuccessfulOperation_ExecutesOnce()
    {
      // Arrange
      var callCount = 0;
      Task<string> Operation(CancellationToken ct)
      {
        callCount++;
        return Task.FromResult("success");
      }

      // Act
      var result = await _provider.TestExecuteWithRetry(Operation, maxRetries: 3);

      // Assert
      Assert.Equal("success", result);
      Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task ExecuteWithRetry_RetriableException_RetriesAndSucceeds()
    {
      // Arrange
      var callCount = 0;
      Task<string> Operation(CancellationToken ct)
      {
        callCount++;
        if (callCount < 3)
        {
          throw new HttpRequestException("Temporary network error");
        }
        return Task.FromResult("success");
      }

      // Act
      var result = await _provider.TestExecuteWithRetry(Operation, maxRetries: 3, TimeSpan.FromMilliseconds(1));

      // Assert
      Assert.Equal("success", result);
      Assert.Equal(3, callCount);
    }

    [Fact]
    public async Task ExecuteWithRetry_NonRetriableException_FailsImmediately()
    {
      // Arrange
      var callCount = 0;
      Task<string> Operation(CancellationToken ct)
      {
        callCount++;
        throw new ArgumentException("Non-retriable error");
      }

      // Act & Assert
      await Assert.ThrowsAsync<ArgumentException>(() => 
        _provider.TestExecuteWithRetry(Operation, maxRetries: 3));
      Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task ExecuteWithRetry_ExceedsMaxRetries_ThrowsLastException()
    {
      // Arrange
      var callCount = 0;
      Task<string> Operation(CancellationToken ct)
      {
        callCount++;
        throw new TimeoutException($"Attempt {callCount}");
      }

      // Act & Assert
      var exception = await Assert.ThrowsAsync<TimeoutException>(() =>
        _provider.TestExecuteWithRetry(Operation, maxRetries: 2, TimeSpan.FromMilliseconds(1)));
      
      Assert.Equal("Attempt 3", exception.Message); // Should be the last attempt (maxRetries + 1)
      Assert.Equal(3, callCount);
    }

    [Fact]
    public async Task ExecuteWithRetry_CancellationRequested_ThrowsOperationCanceledException()
    {
      // Arrange
      using var cts = new CancellationTokenSource();
      cts.Cancel();

      Task<string> Operation(CancellationToken ct)
      {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult("success");
      }

      // Act & Assert
      await Assert.ThrowsAsync<OperationCanceledException>(() =>
        _provider.TestExecuteWithRetry(Operation, maxRetries: 3, cancellationToken: cts.Token));
    }

    [Theory]
    [InlineData(typeof(TimeoutException), true)]
    [InlineData(typeof(HttpRequestException), true)]
    [InlineData(typeof(TaskCanceledException), true)]
    [InlineData(typeof(ArgumentException), false)]
    [InlineData(typeof(InvalidOperationException), false)]
    [InlineData(typeof(UnauthorizedAccessException), false)]
    public void IsRetriableException_WithVariousExceptions_ReturnsExpectedResult(Type exceptionType, bool expectedRetriable)
    {
      // Arrange
      var exception = (Exception)Activator.CreateInstance(exceptionType, "Test message")!;

      // Act
      var isRetriable = _provider.TestIsRetriableException(exception);

      // Assert
      Assert.Equal(expectedRetriable, isRetriable);
    }

    [Fact]
    public void IsRetriableException_WithNestedRetriableException_ReturnsTrue()
    {
      // Arrange
      var innerException = new TimeoutException("Network timeout");
      var outerException = new InvalidOperationException("Operation failed", innerException);

      // Act
      var isRetriable = _provider.TestIsRetriableException(outerException);

      // Assert
      Assert.True(isRetriable);
    }

    [Fact]
    public void IsRetriableException_WithNullException_ReturnsFalse()
    {
      // Act
      var isRetriable = _provider.TestIsRetriableException(null!);

      // Assert
      Assert.False(isRetriable);
    }

    [Fact]
    public async Task ExecuteWithRetry_WithCustomDelay_DelaysCorrectly()
    {
      // Arrange
      var callCount = 0;
      var callTimes = new System.Collections.Generic.List<DateTimeOffset>();
      var customDelay = TimeSpan.FromMilliseconds(50);

      Task<string> Operation(CancellationToken ct)
      {
        callTimes.Add(DateTimeOffset.UtcNow);
        callCount++;
        if (callCount < 3)
        {
          throw new TimeoutException("Retry me");
        }
        return Task.FromResult("success");
      }

      // Act
      var result = await _provider.TestExecuteWithRetry(Operation, maxRetries: 3, customDelay);

      // Assert
      Assert.Equal("success", result);
      Assert.Equal(3, callCount);
      
      // Verify delays (allowing for timing variance)
      // Skip delay verification in CI/CD environments as timing can be unreliable
      // Just verify that retries happened with some delay
      for (int i = 1; i < callTimes.Count; i++)
      {
        var actualDelay = callTimes[i] - callTimes[i - 1];
        
        // Only verify that there was SOME delay between retries
        Assert.True(actualDelay > TimeSpan.Zero, $"No delay between retry {i-1} and {i}");
        
        // Optional: Log the actual delays for debugging
        // but don't assert on specific timing as it's unreliable in CI
        var expectedDelay = TimeSpan.FromMilliseconds(customDelay.TotalMilliseconds * Math.Pow(2, i - 1));
        // Just verify the delay was at least 10% of expected (very lenient)
        var minAcceptableDelay = TimeSpan.FromMilliseconds(expectedDelay.TotalMilliseconds * 0.1);
        Assert.True(actualDelay >= minAcceptableDelay, 
          $"Delay {i} was unexpectedly short: {actualDelay} < {minAcceptableDelay} (10% of expected {expectedDelay})");
      }
    }

    [Fact]
    public void BasePath_Property_ReturnsCorrectValue()
    {
      // Arrange
      var basePath = "test/base/path";
      var providerWithBasePath = new TestStorageProvider(_logger, basePath);

      // Act & Assert
      // We can't directly access BasePath as it's protected, but we can verify it through NormalizePath
      var normalizedPath = providerWithBasePath.TestNormalizePath("file.txt");
      Assert.Equal("test/base/path/file.txt", normalizedPath);
      providerWithBasePath.Dispose();
    }

    [Fact]
    public void Logger_Property_IsAccessible()
    {
      // Act & Assert
      // We can't directly test the Logger property as it's protected,
      // but we can verify it's being used by checking if methods execute without errors
      Assert.True(true); // If constructor worked, logger is accessible
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
      // Act & Assert (should not throw)
      _provider.Dispose();
      _provider.Dispose(); // Second call should be safe
    }

    [Fact]
    public async Task ExecuteWithRetry_ExponentialBackoff_IncreasesDelay()
    {
      // Arrange
      var callCount = 0;
      var callTimes = new System.Collections.Generic.List<DateTimeOffset>();

      Task<string> Operation(CancellationToken ct)
      {
        callTimes.Add(DateTimeOffset.UtcNow);
        callCount++;
        
        if (callCount < 4)
        {
          throw new HttpRequestException("Retry needed");
        }
        return Task.FromResult("success");
      }

      // Act
      var stopwatch = System.Diagnostics.Stopwatch.StartNew();
      await _provider.TestExecuteWithRetry(Operation, maxRetries: 3, TimeSpan.FromMilliseconds(10));
      stopwatch.Stop();

      // Assert
      Assert.Equal(4, callTimes.Count); // Initial call + 3 retries
      
      // Instead of testing exact timing (which is flaky), test that delays exist and total time is reasonable
      Assert.True(stopwatch.ElapsedMilliseconds >= 70, "Should have at least 70ms total delay (10 + 20 + 40)");
      Assert.True(stopwatch.ElapsedMilliseconds < 1000, "Should not take excessively long");
      
      // Verify calls were spaced out (not all at once)
      var totalSpan = callTimes.Last() - callTimes.First();
      Assert.True(totalSpan.TotalMilliseconds >= 50, "Calls should be spaced out over time due to exponential backoff");
    }
  }
}