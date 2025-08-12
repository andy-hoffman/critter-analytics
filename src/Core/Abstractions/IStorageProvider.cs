namespace Critter.Analytics.Core.Abstractions;

/// <summary>
/// Abstraction for storage providers (S3, Azure Blob, Google Cloud, etc.)
/// </summary>
public interface IStorageProvider : IDisposable
{
  /// <summary>
  /// Writes data to the specified path
  /// </summary>
  /// <param name="data">The data to write</param>
  /// <param name="path">The storage path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>The final path where the data was stored</returns>
  Task<string> WriteAsync(
    Stream data, 
    string path, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads data from the specified path
  /// </summary>
  /// <param name="path">The storage path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Stream containing the data</returns>
  Task<Stream> ReadAsync(
    string path, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Checks if data exists at the specified path
  /// </summary>
  /// <param name="path">The storage path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>True if the data exists, false otherwise</returns>
  Task<bool> ExistsAsync(
    string path, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes data at the specified path
  /// </summary>
  /// <param name="path">The storage path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  Task DeleteAsync(
    string path, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Checks the health of the storage provider
  /// </summary>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>True if the provider is healthy, false otherwise</returns>
  Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets metadata about the stored data
  /// </summary>
  /// <param name="path">The storage path</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>Metadata dictionary</returns>
  Task<Dictionary<string, string>> GetMetadataAsync(
    string path, 
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists files at the specified path prefix
  /// </summary>
  /// <param name="pathPrefix">The path prefix to search</param>
  /// <param name="cancellationToken">Cancellation token</param>
  /// <returns>List of file paths</returns>
  Task<IReadOnlyList<string>> ListAsync(
    string pathPrefix, 
    CancellationToken cancellationToken = default);
}