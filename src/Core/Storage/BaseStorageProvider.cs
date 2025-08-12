using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.Core.Storage
{
  public abstract class BaseStorageProvider : IStorageProvider
  {
    protected readonly ILogger Logger;
    protected readonly string BasePath;

    protected BaseStorageProvider(ILogger logger, string basePath = "")
    {
      Logger = logger ?? throw new ArgumentNullException(nameof(logger));
      BasePath = basePath ?? string.Empty;
    }

    public abstract Task<string> WriteAsync(Stream data, string path, CancellationToken cancellationToken = default);

    public abstract Task<Stream> ReadAsync(string path, CancellationToken cancellationToken = default);

    public abstract Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default);

    public abstract Task DeleteAsync(string path, CancellationToken cancellationToken = default);

    public abstract Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default);

    public abstract Task<Dictionary<string, string>> GetMetadataAsync(string path, CancellationToken cancellationToken = default);

    public abstract Task<IReadOnlyList<string>> ListAsync(string pathPrefix, CancellationToken cancellationToken = default);

    protected virtual string NormalizePath(string path)
    {
      // Allow empty paths for some scenarios
      if (path == null)
        throw new ArgumentNullException(nameof(path));

      // Remove leading slash and normalize separators
      path = path.TrimStart('/').Replace('\\', '/');
      
      // Remove duplicate slashes
      while (path.Contains("//"))
      {
        path = path.Replace("//", "/");
      }
      
      // Remove trailing slash unless it's the root
      if (path.Length > 0 && path.EndsWith("/"))
      {
        path = path.TrimEnd('/');
      }
      
      // Combine with base path if specified
      if (!string.IsNullOrEmpty(BasePath))
      {
        var normalizedBasePath = BasePath.TrimStart('/').TrimEnd('/');
        path = $"{normalizedBasePath}/{path}";
      }

      return path;
    }

    protected virtual async Task<T> ExecuteWithRetry<T>(
      Func<CancellationToken, Task<T>> operation,
      int maxRetries = 3,
      TimeSpan? initialDelay = null,
      CancellationToken cancellationToken = default)
    {
      var delay = initialDelay ?? TimeSpan.FromMilliseconds(100);
      var attempt = 0;

      while (true)
      {
        try
        {
          return await operation(cancellationToken);
        }
        catch (Exception ex) when (attempt < maxRetries && IsRetriableException(ex))
        {
          attempt++;
          Logger.LogWarning(ex, 
            "Storage operation failed (attempt {Attempt}/{MaxRetries}). Retrying in {Delay}ms", 
            attempt, maxRetries + 1, delay.TotalMilliseconds);

          await Task.Delay(delay, cancellationToken);
          delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * 2); // Exponential backoff
        }
      }
    }

    protected virtual async Task ExecuteWithRetry(
      Func<CancellationToken, Task> operation,
      int maxRetries = 3,
      TimeSpan? initialDelay = null,
      CancellationToken cancellationToken = default)
    {
      await ExecuteWithRetry(async ct =>
      {
        await operation(ct);
        return true;
      }, maxRetries, initialDelay, cancellationToken);
    }

    protected virtual bool IsRetriableException(Exception exception)
    {
      // Base implementation - derived classes should override for provider-specific logic
      if (exception == null) return false;
      
      // Check the exception itself
      if (exception is TimeoutException ||
          exception is TaskCanceledException ||
          exception is HttpRequestException ||
          (exception is IOException ioEx && IsTransientIOException(ioEx)))
      {
        return true;
      }
      
      // Check inner exception
      if (exception.InnerException != null)
      {
        return IsRetriableException(exception.InnerException);
      }
      
      return false;
    }

    private static bool IsTransientIOException(IOException ex)
    {
      // Check for common transient IO exceptions
      var message = ex.Message?.ToLowerInvariant() ?? string.Empty;
      return message.Contains("timeout") ||
             message.Contains("connection") ||
             message.Contains("network") ||
             message.Contains("temporary");
    }

    protected virtual void ValidateStream(Stream stream)
    {
      if (stream == null)
        throw new ArgumentNullException(nameof(stream));

      if (!stream.CanRead)
        throw new ArgumentException("Stream must be readable", nameof(stream));

      // Empty streams are valid - they just have no content
      // Only non-seekable streams need special handling
    }

    protected virtual long GetStreamSize(Stream stream)
    {
      if (stream.CanSeek)
      {
        return stream.Length;
      }

      // For non-seekable streams, we'll need to read into memory first
      // This is not ideal but necessary for some operations
      Logger.LogWarning("Stream is not seekable, reading into memory to determine size");
      return -1; // Indicate unknown size
    }

    public virtual void Dispose()
    {
      // Base implementation does nothing
      // Derived classes should override to clean up resources
    }
  }
}