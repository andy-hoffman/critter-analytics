using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Exceptions;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Writers;

namespace Critter.Analytics.Core.Exporters;

/// <summary>
/// Base class for exporters that properly uses the structured exception hierarchy
/// This demonstrates how to throw and handle analytics exceptions
/// </summary>
public abstract class ExporterBaseWithExceptions
{
  protected readonly ILogger Logger;
  protected readonly IStorageProvider StorageProvider;
  protected readonly IParquetWriter ParquetWriter;
  
  protected ExporterBaseWithExceptions(
    ILogger logger,
    IStorageProvider storageProvider,
    IParquetWriter parquetWriter)
  {
    Logger = logger;
    StorageProvider = storageProvider;
    ParquetWriter = parquetWriter;
  }
  
  /// <summary>
  /// Example method showing how to properly throw structured exceptions
  /// </summary>
  protected async Task<ComponentExportResult> ExecuteExportWithProperExceptions(
    string exportType,
    Func<Task<ExportData>> dataRetriever,
    Func<ExportData, Task<string>> dataWriter)
  {
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      // Validate configuration
      ValidateConfiguration(exportType);
      
      // Retrieve data with proper exception handling
      var data = await RetrieveDataWithTimeout(dataRetriever, exportType);
      
      // Write data with proper exception handling
      var outputPath = await WriteDataWithRetry(data, dataWriter, exportType);
      
      stopwatch.Stop();
      
      return new ComponentExportResult
      {
        Type = exportType,
        Success = true,
        RecordCount = data.RecordCount,
        LastSequence = data.LastSequence,
        Duration = stopwatch.Elapsed
      };
    }
    catch (AnalyticsException ex)
    {
      // Analytics exceptions are already structured - just log and re-throw
      Logger.LogError(ex, 
        "Export failed with {ErrorCode}: {Category}", 
        ex.ErrorCode, 
        ex.Category);
      
      foreach (var (key, value) in ex.Context)
      {
        Logger.LogDebug("  Context - {Key}: {Value}", key, value);
      }
      
      throw;
    }
    catch (Exception ex)
    {
      // Wrap unexpected exceptions in our hierarchy
      var wrappedException = ExceptionWrapper.WrapException(ex, exportType);
      
      Logger.LogError(wrappedException, 
        "Unexpected error during export: {ErrorCode}", 
        wrappedException.ErrorCode);
      
      throw wrappedException;
    }
  }
  
  private void ValidateConfiguration(string exportType)
  {
    // Example: Check required configuration
    if (StorageProvider == null)
    {
      throw new MissingConfigurationException(
        "Storage provider is not configured",
        "Storage.Provider")
        .WithContext("export_type", exportType);
    }
    
    // Example: Validate configuration values
    var bufferSize = GetBufferSize();
    if (bufferSize <= 0 || bufferSize > 1_000_000)
    {
      throw new InvalidConfigurationException(
        $"Buffer size must be between 1 and 1,000,000",
        "Export.BufferSize",
        bufferSize,
        expectedFormat: "1-1000000")
        .WithContext("export_type", exportType);
    }
  }
  
  private async Task<ExportData> RetrieveDataWithTimeout(
    Func<Task<ExportData>> dataRetriever,
    string exportType)
  {
    var timeout = TimeSpan.FromMinutes(5);
    using var cts = new CancellationTokenSource(timeout);
    
    try
    {
      var dataTask = dataRetriever();
      var timeoutTask = Task.Delay(timeout, cts.Token);
      
      var completedTask = await Task.WhenAny(dataTask, timeoutTask);
      
      if (completedTask == timeoutTask)
      {
        throw new DatabaseTimeoutException(
          $"Data retrieval timed out after {timeout.TotalSeconds} seconds",
          timeout)
          .WithContext("export_type", exportType)
          .WithContext("operation", "data_retrieval");
      }
      
      return await dataTask;
    }
    catch (TaskCanceledException)
    {
      throw new DatabaseTimeoutException(
        $"Data retrieval was cancelled after {timeout.TotalSeconds} seconds",
        timeout)
        .WithContext("export_type", exportType);
    }
    catch (Exception ex) when (IsConnectionError(ex))
    {
      throw new DatabaseConnectionException(
        $"Failed to connect to database: {ex.Message}",
        ex)
        .WithContext("export_type", exportType);
    }
    catch (Exception ex) when (IsDeadlockError(ex))
    {
      throw new DatabaseDeadlockException(
        $"Database deadlock detected: {ex.Message}",
        ex)
        .WithContext("export_type", exportType);
    }
  }
  
  private async Task<string> WriteDataWithRetry(
    ExportData data,
    Func<ExportData, Task<string>> dataWriter,
    string exportType)
  {
    const int maxRetries = 3;
    var retryCount = 0;
    
    while (retryCount < maxRetries)
    {
      try
      {
        return await dataWriter(data);
      }
      catch (UnauthorizedAccessException ex)
      {
        // Authorization errors should not be retried
        throw new StorageAccessDeniedException(
          $"Access denied when writing to storage: {ex.Message}",
          "unknown",
          ex)
          .WithContext("export_type", exportType)
          .WithContext("retry_count", retryCount);
      }
      catch (Exception ex) when (IsStorageQuotaError(ex))
      {
        // Quota errors should not be retried
        throw new StorageQuotaExceededException(
          $"Storage quota exceeded: {ex.Message}",
          quotaBytes: 0, // Would get from storage provider
          usedBytes: 0,  // Would get from storage provider
          ex)
          .WithContext("export_type", exportType);
      }
      catch (Exception ex) when (IsTransientStorageError(ex))
      {
        retryCount++;
        
        if (retryCount >= maxRetries)
        {
          throw new StorageServiceUnavailableException(
            $"Storage service unavailable after {maxRetries} retries: {ex.Message}",
            ex)
            .WithContext("export_type", exportType)
            .WithContext("retry_count", retryCount);
        }
        
        // Exponential backoff
        var delay = TimeSpan.FromSeconds(Math.Pow(2, retryCount));
        Logger.LogWarning(
          "Storage write failed, retrying in {Delay} seconds (attempt {Retry}/{Max})",
          delay.TotalSeconds, retryCount + 1, maxRetries);
        
        await Task.Delay(delay);
      }
    }
    
    throw new StorageException(
      $"Failed to write data after {maxRetries} attempts",
      "STORAGE_WRITE_FAILED")
      .WithContext("export_type", exportType)
      .WithContext("retry_count", maxRetries);
  }
  
  // Helper methods to identify specific error types
  // These would check for database/storage-specific error codes
  
  private static bool IsConnectionError(Exception ex)
  {
    // Check for connection-related errors
    return ex.GetType().Name.Contains("Connection") ||
           ex.Message.Contains("connection", StringComparison.OrdinalIgnoreCase);
  }
  
  private static bool IsDeadlockError(Exception ex)
  {
    // Check for deadlock errors (Postgres specific example)
    return ex.Message.Contains("deadlock", StringComparison.OrdinalIgnoreCase) ||
           (ex.Data.Contains("SqlState") && ex.Data["SqlState"]?.ToString() == "40P01");
  }
  
  private static bool IsStorageQuotaError(Exception ex)
  {
    // Check for quota errors
    return ex.Message.Contains("quota", StringComparison.OrdinalIgnoreCase) ||
           ex.Message.Contains("space", StringComparison.OrdinalIgnoreCase) ||
           ex.Message.Contains("full", StringComparison.OrdinalIgnoreCase);
  }
  
  private static bool IsTransientStorageError(Exception ex)
  {
    // Check for transient storage errors
    return ex.Message.Contains("unavailable", StringComparison.OrdinalIgnoreCase) ||
           ex.Message.Contains("service", StringComparison.OrdinalIgnoreCase) ||
           ex.Message.Contains("throttl", StringComparison.OrdinalIgnoreCase) ||
           ex.GetType().Name.Contains("Timeout");
  }
  
  private int GetBufferSize()
  {
    // Example method - would get from configuration
    return 10000;
  }
  
  /// <summary>
  /// Example of how to handle partial failures
  /// </summary>
  protected void HandlePartialFailure(
    string exportType,
    List<ComponentExportResult> results,
    DateTime exportDate)
  {
    var successful = results.Where(r => r.Success).ToList();
    var failed = results.Where(r => !r.Success).ToList();
    
    if (failed.Any())
    {
      throw new PartialExportException(
        $"Export partially failed: {failed.Count} of {results.Count} components failed",
        exportType,
        successful.Count,
        failed.Count,
        failed.Select(f => f.Type).ToList(),
        exportDate)
        .WithContext("total_components", results.Count)
        .WithContext("successful_records", successful.Sum(s => s.RecordCount))
        .WithContext("failed_components", string.Join(", ", failed.Select(f => f.Type)));
    }
  }
}

/// <summary>
/// Sample data class for the example
/// </summary>
public class ExportData
{
  public int RecordCount { get; set; }
  public long LastSequence { get; set; }
  public string? OutputPath { get; set; }
  public object? Data { get; set; }
}