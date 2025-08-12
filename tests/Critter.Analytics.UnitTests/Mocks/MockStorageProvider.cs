using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.UnitTests.Mocks;

/// <summary>
/// Mock implementation of IStorageProvider for testing
/// </summary>
public class MockStorageProvider : IStorageProvider
{
  private readonly Dictionary<string, byte[]> _storage = new();
  private readonly Dictionary<string, Dictionary<string, string>> _metadata = new();
  private bool _isHealthy = true;

  public bool ShouldThrowOnWrite { get; set; } = false;

  public async Task<string> WriteAsync(Stream data, string path, CancellationToken cancellationToken = default)
  {
    if (ShouldThrowOnWrite)
      throw new InvalidOperationException("Mock storage provider configured to throw");

    using var memoryStream = new MemoryStream();
    await data.CopyToAsync(memoryStream, cancellationToken);
    _storage[path] = memoryStream.ToArray();
    return path;
  }

  public Task<Stream> ReadAsync(string path, CancellationToken cancellationToken = default)
  {
    if (_storage.TryGetValue(path, out var data))
    {
      return Task.FromResult<Stream>(new MemoryStream(data));
    }
    throw new FileNotFoundException($"Path not found: {path}");
  }

  public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
  {
    return Task.FromResult(_storage.ContainsKey(path));
  }

  public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
  {
    _storage.Remove(path);
    _metadata.Remove(path);
    return Task.CompletedTask;
  }

  public Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default)
  {
    return Task.FromResult(_isHealthy);
  }

  public Task<Dictionary<string, string>> GetMetadataAsync(string path, CancellationToken cancellationToken = default)
  {
    if (_metadata.TryGetValue(path, out var metadata))
    {
      return Task.FromResult(new Dictionary<string, string>(metadata));
    }
    return Task.FromResult(new Dictionary<string, string>());
  }

  public Task<IReadOnlyList<string>> ListAsync(string pathPrefix, CancellationToken cancellationToken = default)
  {
    var matchingPaths = _storage.Keys
      .Where(key => key.StartsWith(pathPrefix))
      .ToList()
      .AsReadOnly();
    return Task.FromResult<IReadOnlyList<string>>(matchingPaths);
  }

  // Helper methods for testing
  public void Clear()
  {
    _storage.Clear();
    _metadata.Clear();
  }

  public void SetHealthStatus(bool isHealthy)
  {
    _isHealthy = isHealthy;
  }

  public void SetMetadata(string path, Dictionary<string, string> metadata)
  {
    _metadata[path] = new Dictionary<string, string>(metadata);
  }

  public int StoredFileCount => _storage.Count;

  public long GetStoredDataSize(string path)
  {
    return _storage.TryGetValue(path, out var data) ? data.Length : 0;
  }

  public IReadOnlyList<string> GetAllStoredPaths()
  {
    return _storage.Keys.ToList().AsReadOnly();
  }

  public IReadOnlyDictionary<string, byte[]> Files => _storage.AsReadOnly();

  public void Dispose()
  {
    _storage.Clear();
    _metadata.Clear();
  }
}