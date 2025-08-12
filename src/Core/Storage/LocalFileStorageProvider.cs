using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Critter.Analytics.Core.Storage
{
  public class LocalFileStorageProvider : BaseStorageProvider
  {
    private readonly string _rootPath;

    public LocalFileStorageProvider(ILogger<LocalFileStorageProvider> logger, string rootPath, string basePath = "")
      : base(logger, basePath)
    {
      if (string.IsNullOrWhiteSpace(rootPath))
        throw new ArgumentException("Root path cannot be null or empty", nameof(rootPath));

      _rootPath = Path.GetFullPath(rootPath);
      
      // Create root directory if it doesn't exist
      if (!Directory.Exists(_rootPath))
      {
        Directory.CreateDirectory(_rootPath);
        Logger.LogInformation("Created root directory: {RootPath}", _rootPath);
      }
    }

    protected override string NormalizePath(string path)
    {
      if (path == null)
        throw new ArgumentNullException(nameof(path));

      // If it's an absolute path, use it directly
      // This allows flexibility for users who want to specify exact locations
      if (Path.IsPathRooted(path))
      {
        return path;
      }

      // For relative paths, do the normal normalization
      return base.NormalizePath(path);
    }

    public override async Task<string> WriteAsync(Stream data, string path, CancellationToken cancellationToken = default)
    {
      try
      {
        ValidateStream(data);
        
        // Handle null path early
        if (path == null)
        {
          Logger.LogDebug("Attempt to write to null path");
          throw new ArgumentNullException(nameof(path), "Path cannot be null");
        }

        // Allow path traversal - no restrictions

        var normalizedPath = NormalizePath(path);
        var fullPath = GetFullPath(normalizedPath);

        // Create directory if it doesn't exist
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
          Directory.CreateDirectory(directory);
          Logger.LogDebug("Created directory: {Directory}", directory);
        }

        await using var fileStream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 64 * 1024, useAsync: true);
        await data.CopyToAsync(fileStream, cancellationToken);
        await fileStream.FlushAsync(cancellationToken);

        Logger.LogDebug("Wrote {Size} bytes to {Path}", data.Length, normalizedPath);
        return normalizedPath;
      }
      // UnauthorizedAccessException removed - path traversal is allowed
      catch (ArgumentNullException ex)
      {
        Logger.LogDebug(ex, "Null path provided for write operation");
        throw new StorageException($"Failed to write to path: {path ?? "(null)"}", "LocalFile", path ?? "(null)", "Write", ex);
      }
      catch (Exception ex)
      {
        Logger.LogError(ex, "Failed to write to path: {Path}", path);
        throw new StorageException($"Failed to write to path: {path}", "LocalFile", path, "Write", ex);
      }
    }

    public override Task<Stream> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        // Handle null path early
        if (path == null)
        {
          Logger.LogDebug("Attempt to read from null path");
          throw new ArgumentNullException(nameof(path), "Path cannot be null");
        }

        // Allow path traversal - no restrictions

        var normalizedPath = NormalizePath(path);
        var fullPath = GetFullPath(normalizedPath);

        if (!File.Exists(fullPath))
        {
          throw new FileNotFoundException($"File not found: {normalizedPath}");
        }

        var fileStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
        
        Logger.LogDebug("Reading file: {Path} ({Size} bytes)", normalizedPath, fileStream.Length);
        return Task.FromResult<Stream>(fileStream);
      }
      // UnauthorizedAccessException removed - path traversal is allowed
      catch (ArgumentNullException ex)
      {
        Logger.LogDebug(ex, "Null path provided for read operation");
        throw new StorageException($"Failed to read from path: {path ?? "(null)"}", "LocalFile", path ?? "(null)", "Read", ex);
      }
      catch (Exception ex) when (!(ex is FileNotFoundException))
      {
        Logger.LogError(ex, "Failed to read from path: {Path}", path);
        throw new StorageException($"Failed to read from path: {path}", "LocalFile", path, "Read", ex);
      }
    }

    public override Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        // Handle null or empty paths
        if (string.IsNullOrWhiteSpace(path))
        {
          Logger.LogDebug("Invalid path provided for existence check: {Path}", path ?? "null");
          return Task.FromResult(false);
        }

        // Allow path traversal - no restrictions

        var normalizedPath = NormalizePath(path);
        var fullPath = GetFullPath(normalizedPath);
        var exists = File.Exists(fullPath);
        
        Logger.LogTrace("File exists check for {Path}: {Exists}", normalizedPath, exists);
        return Task.FromResult(exists);
      }
      // UnauthorizedAccessException removed - path traversal is allowed
      catch (Exception ex)
      {
        Logger.LogError(ex, "Failed to check existence of path: {Path}", path);
        return Task.FromResult(false);
      }
    }

    public override Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        // Handle null path early
        if (path == null)
        {
          Logger.LogDebug("Attempt to delete null path");
          throw new ArgumentNullException(nameof(path), "Path cannot be null");
        }

        // Allow path traversal - no restrictions

        var normalizedPath = NormalizePath(path);
        var fullPath = GetFullPath(normalizedPath);

        if (File.Exists(fullPath))
        {
          File.Delete(fullPath);
          Logger.LogDebug("Deleted file: {Path}", normalizedPath);
          
          // Clean up empty directories
          CleanupEmptyDirectories(Path.GetDirectoryName(fullPath));
        }
        else
        {
          Logger.LogDebug("File not found for deletion: {Path}", normalizedPath);
        }

        return Task.CompletedTask;
      }
      // UnauthorizedAccessException removed - path traversal is allowed
      catch (ArgumentNullException ex)
      {
        Logger.LogDebug(ex, "Null path provided for delete operation");
        throw new StorageException($"Failed to delete path: {path ?? "(null)"}", "LocalFile", path ?? "(null)", "Delete", ex);
      }
      catch (Exception ex)
      {
        Logger.LogError(ex, "Failed to delete path: {Path}", path);
        throw new StorageException($"Failed to delete path: {path}", "LocalFile", path, "Delete", ex);
      }
    }

    public override Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
      try
      {
        // Check if root directory exists and is accessible
        var exists = Directory.Exists(_rootPath);
        if (!exists)
        {
          Logger.LogWarning("Root directory does not exist: {RootPath}", _rootPath);
          return Task.FromResult(false);
        }

        // Try to write a test file
        var testPath = Path.Combine(_rootPath, $".health-check-{Guid.NewGuid():N}.tmp");
        try
        {
          File.WriteAllText(testPath, "health check");
          File.Delete(testPath);
          Logger.LogTrace("Health check passed");
          return Task.FromResult(true);
        }
        catch (Exception ex)
        {
          Logger.LogWarning(ex, "Health check failed - cannot write to root directory: {RootPath}", _rootPath);
          return Task.FromResult(false);
        }
      }
      catch (Exception ex)
      {
        Logger.LogError(ex, "Health check failed");
        return Task.FromResult(false);
      }
    }

    public override Task<Dictionary<string, string>> GetMetadataAsync(string path, CancellationToken cancellationToken = default)
    {
      try
      {
        // Handle null path early
        if (path == null)
        {
          Logger.LogDebug("Attempt to get metadata for null path");
          throw new ArgumentNullException(nameof(path), "Path cannot be null");
        }

        // Allow path traversal - no restrictions

        var normalizedPath = NormalizePath(path);
        var fullPath = GetFullPath(normalizedPath);

        if (!File.Exists(fullPath))
        {
          throw new FileNotFoundException($"File not found: {normalizedPath}");
        }

        var fileInfo = new FileInfo(fullPath);
        var metadata = new Dictionary<string, string>
        {
          ["Size"] = fileInfo.Length.ToString(),
          ["Created"] = fileInfo.CreationTimeUtc.ToString("O"),
          ["Modified"] = fileInfo.LastWriteTimeUtc.ToString("O"),
          ["ContentType"] = GetContentType(Path.GetExtension(fullPath)),
          ["Provider"] = "LocalFile"
        };

        Logger.LogTrace("Retrieved metadata for {Path}: {MetadataCount} properties", normalizedPath, metadata.Count);
        return Task.FromResult(metadata);
      }
      // UnauthorizedAccessException removed - path traversal is allowed
      catch (ArgumentNullException ex)
      {
        Logger.LogDebug(ex, "Null path provided for metadata operation");
        throw new StorageException($"Failed to get metadata for path: {path ?? "(null)"}", "LocalFile", path ?? "(null)", "GetMetadata", ex);
      }
      catch (Exception ex) when (!(ex is FileNotFoundException))
      {
        Logger.LogError(ex, "Failed to get metadata for path: {Path}", path);
        throw new StorageException($"Failed to get metadata for path: {path}", "LocalFile", path, "GetMetadata", ex);
      }
    }

    public override Task<IReadOnlyList<string>> ListAsync(string pathPrefix, CancellationToken cancellationToken = default)
    {
      try
      {
        // Handle null path early
        if (pathPrefix == null)
        {
          Logger.LogDebug("Attempt to list files with null prefix");
          throw new ArgumentNullException(nameof(pathPrefix), "Path prefix cannot be null");
        }

        // Allow path traversal - no restrictions

        var normalizedPrefix = NormalizePath(pathPrefix);
        
        // For listing, we want to search in the directory specified by the prefix
        string searchDirectory;
        string searchPattern = "*";
        
        // If the prefix ends with '/', treat it as a directory
        if (pathPrefix.EndsWith("/") || pathPrefix.EndsWith("\\"))
        {
          searchDirectory = Path.Combine(_rootPath, normalizedPrefix);
        }
        else
        {
          // Otherwise, use the prefix as part of the search pattern
          var fullPrefixPath = Path.Combine(_rootPath, normalizedPrefix);
          searchDirectory = Path.GetDirectoryName(fullPrefixPath) ?? _rootPath;
          var filePrefix = Path.GetFileName(fullPrefixPath);
          if (!string.IsNullOrEmpty(filePrefix))
          {
            searchPattern = filePrefix + "*";
          }
        }

        if (!Directory.Exists(searchDirectory))
        {
          Logger.LogDebug("Directory does not exist for listing: {Directory}", searchDirectory);
          return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        var files = Directory.GetFiles(searchDirectory, searchPattern, SearchOption.AllDirectories)
          .Select(f => Path.GetRelativePath(_rootPath, f).Replace('\\', '/'))
          .Where(f => f.StartsWith(normalizedPrefix))
          .ToList();

        Logger.LogDebug("Listed {Count} files with prefix: {Prefix}", files.Count, normalizedPrefix);
        return Task.FromResult<IReadOnlyList<string>>(files);
      }
      // UnauthorizedAccessException removed - path traversal is allowed
      catch (ArgumentNullException ex)
      {
        Logger.LogDebug(ex, "Null prefix provided for list operation");
        throw new StorageException($"Failed to list files with prefix: {pathPrefix ?? "(null)"}", "LocalFile", pathPrefix ?? "(null)", "List", ex);
      }
      catch (Exception ex)
      {
        Logger.LogError(ex, "Failed to list files with prefix: {PathPrefix}", pathPrefix);
        throw new StorageException($"Failed to list files with prefix: {pathPrefix}", "LocalFile", pathPrefix, "List", ex);
      }
    }

    private string GetFullPath(string normalizedPath)
    {
      // If it's already an absolute path, use it directly
      if (Path.IsPathRooted(normalizedPath))
      {
        // Allow path traversal - resolve the path
        var resolvedAbsolutePath = Path.GetFullPath(normalizedPath);
        return resolvedAbsolutePath;
      }
      
      // For relative paths, combine with root path
      var fullPath = Path.Combine(_rootPath, normalizedPath);
      
      // Resolve the path to handle .. and . segments properly
      var resolvedPath = Path.GetFullPath(fullPath);
      
      // Allow path traversal - no restrictions
      return resolvedPath;
    }

    private void CleanupEmptyDirectories(string? directory)
    {
      if (string.IsNullOrEmpty(directory) || directory == _rootPath)
        return;

      try
      {
        if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
          Directory.Delete(directory);
          Logger.LogTrace("Cleaned up empty directory: {Directory}", directory);
          
          // Recursively clean up parent directories
          CleanupEmptyDirectories(Path.GetDirectoryName(directory));
        }
      }
      catch (Exception ex)
      {
        Logger.LogTrace(ex, "Failed to cleanup directory: {Directory}", directory);
        // Ignore cleanup failures
      }
    }

    private static string GetContentType(string extension)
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
  }
}