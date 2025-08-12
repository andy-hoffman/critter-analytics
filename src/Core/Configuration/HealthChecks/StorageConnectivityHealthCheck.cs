using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;

namespace Critter.Analytics.Core.Configuration.HealthChecks
{
  /// <summary>
  /// Health check for validating storage provider connectivity and configuration
  /// </summary>
  public class StorageConnectivityHealthCheck : IHealthCheck
  {
    private readonly IStorageProvider _storageProvider;
    private readonly IOptionsMonitor<AnalyticsOptions> _optionsMonitor;
    private readonly ILogger<StorageConnectivityHealthCheck> _logger;

    public StorageConnectivityHealthCheck(
      IStorageProvider storageProvider,
      IOptionsMonitor<AnalyticsOptions> optionsMonitor,
      ILogger<StorageConnectivityHealthCheck> logger)
    {
      _storageProvider = storageProvider;
      _optionsMonitor = optionsMonitor;
      _logger = logger;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
      HealthCheckContext context,
      CancellationToken cancellationToken = default)
    {
      try
      {
        var options = _optionsMonitor.CurrentValue;
        var data = new Dictionary<string, object>();

        // Basic storage configuration info
        data["Provider"] = options.Storage.Provider.ToString();
        data["MaxRetryAttempts"] = options.Storage.MaxRetryAttempts;
        data["Timeout"] = options.Storage.Timeout.ToString();

        // Provider-specific information
        switch (options.Storage.Provider)
        {
          case StorageProvider.S3:
            data["BucketName"] = options.Storage.BucketName ?? "Not configured";
            data["Region"] = options.Storage.Region ?? "Not configured";
            data["Prefix"] = options.Storage.Prefix ?? "None";
            break;
          case StorageProvider.AzureBlob:
            data["ContainerName"] = options.Storage.ContainerName ?? "Not configured";
            break;
          case StorageProvider.GoogleCloud:
            data["BucketName"] = options.Storage.BucketName ?? "Not configured";
            data["ProjectId"] = options.Storage.ProjectId ?? "Not configured";
            break;
          case StorageProvider.Local:
            data["LocalPath"] = options.Storage.LocalPath ?? "Not configured";
            break;
        }

        // Test storage connectivity
        var startTime = DateTime.UtcNow;
        var isHealthy = await _storageProvider.CheckHealthAsync();
        var duration = DateTime.UtcNow - startTime;

        data["ConnectivityCheck"] = isHealthy ? "Success" : "Failed";
        data["ResponseTime"] = duration.TotalMilliseconds;

        if (!isHealthy)
        {
          _logger.LogError("Storage provider connectivity check failed for provider: {Provider}", 
            options.Storage.Provider);
          return HealthCheckResult.Unhealthy(
            $"Storage provider ({options.Storage.Provider}) is not accessible",
            data: data);
        }

        // Check response time
        if (duration > TimeSpan.FromSeconds(5))
        {
          _logger.LogWarning("Storage provider response time is slow: {Duration}ms for provider: {Provider}", 
            duration.TotalMilliseconds, options.Storage.Provider);
          return HealthCheckResult.Degraded(
            $"Storage provider ({options.Storage.Provider}) response time is slow ({duration.TotalMilliseconds:F0}ms)",
            data: data);
        }

        // Perform a simple write/read test for non-local storage
        if (options.Storage.Provider != StorageProvider.Local)
        {
          await PerformWriteReadTest(data);
        }

        _logger.LogDebug("Storage connectivity check passed for provider: {Provider}", options.Storage.Provider);
        return HealthCheckResult.Healthy(
          $"Storage provider ({options.Storage.Provider}) is accessible",
          data);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Storage connectivity health check failed");
        return HealthCheckResult.Unhealthy(
          "Storage connectivity check failed",
          exception: ex);
      }
    }

    private async Task PerformWriteReadTest(Dictionary<string, object> data)
    {
      try
      {
        var testFileName = $"health-check-{Guid.NewGuid()}.txt";
        var testContent = "Health check test";

        // Write test file
        using var writeStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(testContent));
        var writeStartTime = DateTime.UtcNow;
        var writePath = await _storageProvider.WriteAsync(writeStream, testFileName);
        var writeDuration = DateTime.UtcNow - writeStartTime;

        data["WriteTest"] = "Success";
        data["WriteTime"] = writeDuration.TotalMilliseconds;

        // Read test file
        var readStartTime = DateTime.UtcNow;
        using var readStream = await _storageProvider.ReadAsync(writePath);
        using var reader = new StreamReader(readStream);
        var readContent = await reader.ReadToEndAsync();
        var readDuration = DateTime.UtcNow - readStartTime;

        data["ReadTest"] = readContent == testContent ? "Success" : "Failed";
        data["ReadTime"] = readDuration.TotalMilliseconds;

        // Clean up test file
        await _storageProvider.DeleteAsync(writePath);
        data["CleanupTest"] = "Success";

        if (readContent != testContent)
        {
          throw new InvalidOperationException("Read test failed - content mismatch");
        }
      }
      catch (Exception ex)
      {
        data["WriteReadTest"] = "Failed";
        data["WriteReadTestError"] = ex.Message;
        _logger.LogWarning(ex, "Storage write/read test failed");
        throw;
      }
    }
  }
}