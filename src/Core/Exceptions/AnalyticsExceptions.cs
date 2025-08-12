using System;

namespace Critter.Analytics.Core.Exceptions;

/// <summary>
/// Base exception for all analytics-specific errors
/// Provides structured error information without relying on message string matching
/// </summary>
public abstract class AnalyticsException : Exception
{
  /// <summary>
  /// The category of error for proper classification and handling
  /// </summary>
  public abstract ExportErrorCategory Category { get; }
  
  /// <summary>
  /// Whether this error is transient and should be retried
  /// </summary>
  public abstract bool IsTransient { get; }
  
  /// <summary>
  /// Structured error code for precise error identification
  /// </summary>
  public string ErrorCode { get; }
  
  /// <summary>
  /// Additional context about the error
  /// </summary>
  public Dictionary<string, object> Context { get; }
  
  protected AnalyticsException(string message, string errorCode, Exception? innerException = null)
    : base(message, innerException)
  {
    ErrorCode = errorCode;
    Context = new Dictionary<string, object>();
  }
  
  /// <summary>
  /// Add contextual information to the exception
  /// </summary>
  public AnalyticsException WithContext(string key, object value)
  {
    Context[key] = value;
    return this;
  }
}

/// <summary>
/// Database-related exceptions
/// </summary>
public class DatabaseException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Database;
  public override bool IsTransient { get; }
  
  public DatabaseException(string message, string errorCode = "DB_ERROR", Exception? innerException = null, bool isTransient = true)
    : base(message, errorCode, innerException)
  {
    IsTransient = isTransient;
  }
}

/// <summary>
/// Specific database connection exception
/// </summary>
public class DatabaseConnectionException : DatabaseException
{
  public DatabaseConnectionException(string message, Exception? innerException = null)
    : base(message, "DB_CONNECTION_FAILED", innerException, isTransient: true)
  {
  }
}

/// <summary>
/// Database deadlock exception
/// </summary>
public class DatabaseDeadlockException : DatabaseException
{
  public DatabaseDeadlockException(string message, Exception? innerException = null)
    : base(message, "DB_DEADLOCK", innerException, isTransient: true)
  {
  }
}

/// <summary>
/// Database query timeout exception
/// </summary>
public class DatabaseTimeoutException : DatabaseException
{
  public TimeSpan Timeout { get; }
  
  public DatabaseTimeoutException(string message, TimeSpan timeout, Exception? innerException = null)
    : base(message, "DB_TIMEOUT", innerException, isTransient: true)
  {
    Timeout = timeout;
    WithContext("timeout_seconds", timeout.TotalSeconds);
  }
}

/// <summary>
/// Storage-related exceptions
/// </summary>
public class StorageException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Storage;
  public override bool IsTransient { get; }
  
  public StorageException(string message, string errorCode = "STORAGE_ERROR", Exception? innerException = null, bool isTransient = true)
    : base(message, errorCode, innerException)
  {
    IsTransient = isTransient;
  }
}

/// <summary>
/// Storage access denied exception
/// </summary>
public class StorageAccessDeniedException : StorageException
{
  public string ResourcePath { get; }
  
  public StorageAccessDeniedException(string message, string resourcePath, Exception? innerException = null)
    : base(message, "STORAGE_ACCESS_DENIED", innerException, isTransient: false)
  {
    ResourcePath = resourcePath;
    WithContext("resource_path", resourcePath);
  }
}

/// <summary>
/// Storage quota exceeded exception
/// </summary>
public class StorageQuotaExceededException : StorageException
{
  public long QuotaBytes { get; }
  public long UsedBytes { get; }
  
  public StorageQuotaExceededException(string message, long quotaBytes, long usedBytes, Exception? innerException = null)
    : base(message, "STORAGE_QUOTA_EXCEEDED", innerException, isTransient: false)
  {
    QuotaBytes = quotaBytes;
    UsedBytes = usedBytes;
    WithContext("quota_bytes", quotaBytes);
    WithContext("used_bytes", usedBytes);
  }
}

/// <summary>
/// Storage service unavailable exception
/// </summary>
public class StorageServiceUnavailableException : StorageException
{
  public StorageServiceUnavailableException(string message, Exception? innerException = null)
    : base(message, "STORAGE_SERVICE_UNAVAILABLE", innerException, isTransient: true)
  {
  }
}

/// <summary>
/// Network-related exceptions
/// </summary>
public class NetworkException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Network;
  public override bool IsTransient => true; // Network errors are typically transient
  
  public NetworkException(string message, string errorCode = "NETWORK_ERROR", Exception? innerException = null)
    : base(message, errorCode, innerException)
  {
  }
}

/// <summary>
/// Network timeout exception
/// </summary>
public class NetworkTimeoutException : NetworkException
{
  public TimeSpan Timeout { get; }
  
  public NetworkTimeoutException(string message, TimeSpan timeout, Exception? innerException = null)
    : base(message, "NETWORK_TIMEOUT", innerException)
  {
    Timeout = timeout;
    WithContext("timeout_seconds", timeout.TotalSeconds);
  }
}

/// <summary>
/// Network connectivity exception
/// </summary>
public class NetworkConnectivityException : NetworkException
{
  public string Endpoint { get; }
  
  public NetworkConnectivityException(string message, string endpoint, Exception? innerException = null)
    : base(message, "NETWORK_CONNECTIVITY_LOST", innerException)
  {
    Endpoint = endpoint;
    WithContext("endpoint", endpoint);
  }
}

/// <summary>
/// Rate limiting exception for when API limits are exceeded
/// </summary>
public class RateLimitException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Network;
  public override bool IsTransient => true; // Rate limits are temporary
  
  public int? RetryAfterSeconds { get; }
  public string? RateLimitType { get; }
  
  public RateLimitException(string message, int? retryAfterSeconds = null, string? rateLimitType = null, Exception? innerException = null)
    : base(message, "RATE_LIMIT_EXCEEDED", innerException)
  {
    RetryAfterSeconds = retryAfterSeconds;
    RateLimitType = rateLimitType;
    
    if (retryAfterSeconds.HasValue)
    {
      WithContext("retry_after_seconds", retryAfterSeconds.Value);
    }
    if (rateLimitType != null)
    {
      WithContext("rate_limit_type", rateLimitType);
    }
  }
}

/// <summary>
/// Security-related exceptions
/// </summary>
public class SecurityException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Authorization;
  public override bool IsTransient => false; // Security issues require intervention
  
  public string SecurityContext { get; }
  
  public SecurityException(string message, string securityContext = "unknown", Exception? innerException = null)
    : base(message, "SECURITY_VIOLATION", innerException)
  {
    SecurityContext = securityContext;
    WithContext("security_context", securityContext);
  }
}

/// <summary>
/// Configuration-related exceptions
/// </summary>
public class ConfigurationException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Configuration;
  public override bool IsTransient => false; // Configuration errors are not transient
  
  public string ConfigurationKey { get; }
  
  public ConfigurationException(string message, string configurationKey, string errorCode = "CONFIG_ERROR", Exception? innerException = null)
    : base(message, errorCode, innerException)
  {
    ConfigurationKey = configurationKey;
    WithContext("configuration_key", configurationKey);
  }
}

/// <summary>
/// Invalid configuration value exception
/// </summary>
public class InvalidConfigurationException : ConfigurationException
{
  public object? InvalidValue { get; }
  public string? ExpectedFormat { get; }
  
  public InvalidConfigurationException(string message, string configurationKey, object? invalidValue, string? expectedFormat = null)
    : base(message, configurationKey, "CONFIG_INVALID_VALUE")
  {
    InvalidValue = invalidValue;
    ExpectedFormat = expectedFormat;
    WithContext("invalid_value", invalidValue ?? "null");
    if (expectedFormat != null)
    {
      WithContext("expected_format", expectedFormat);
    }
  }
}

/// <summary>
/// Missing configuration exception
/// </summary>
public class MissingConfigurationException : ConfigurationException
{
  public MissingConfigurationException(string message, string configurationKey)
    : base(message, configurationKey, "CONFIG_MISSING")
  {
  }
}

/// <summary>
/// Authorization-related exceptions
/// </summary>
public class AuthorizationException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Authorization;
  public override bool IsTransient => false; // Auth errors typically require intervention
  
  public string Resource { get; }
  public string? RequiredPermission { get; }
  
  public AuthorizationException(string message, string resource, string? requiredPermission = null, Exception? innerException = null)
    : base(message, "AUTH_FAILED", innerException)
  {
    Resource = resource;
    RequiredPermission = requiredPermission;
    WithContext("resource", resource);
    if (requiredPermission != null)
    {
      WithContext("required_permission", requiredPermission);
    }
  }
}

/// <summary>
/// Memory-related exceptions
/// </summary>
public class MemoryException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.Memory;
  public override bool IsTransient => true; // Memory issues might resolve
  
  public long RequestedBytes { get; }
  public long AvailableBytes { get; }
  
  public MemoryException(string message, long requestedBytes, long availableBytes, Exception? innerException = null)
    : base(message, "MEMORY_EXHAUSTED", innerException)
  {
    RequestedBytes = requestedBytes;
    AvailableBytes = availableBytes;
    WithContext("requested_bytes", requestedBytes);
    WithContext("available_bytes", availableBytes);
  }
}

/// <summary>
/// Circuit breaker exceptions
/// </summary>
public class CircuitBreakerException : AnalyticsException
{
  public override ExportErrorCategory Category => ExportErrorCategory.CircuitBreaker;
  public override bool IsTransient => true; // Circuit breaker will eventually close
  
  public string CircuitName { get; }
  public int FailureCount { get; }
  public TimeSpan RetryAfter { get; }
  
  public CircuitBreakerException(string message, string circuitName, int failureCount, TimeSpan retryAfter, Exception? innerException = null)
    : base(message, "CIRCUIT_BREAKER_OPEN", innerException)
  {
    CircuitName = circuitName;
    FailureCount = failureCount;
    RetryAfter = retryAfter;
    WithContext("circuit_name", circuitName);
    WithContext("failure_count", failureCount);
    WithContext("retry_after_seconds", retryAfter.TotalSeconds);
  }
}

/// <summary>
/// Export-specific exceptions
/// </summary>
public class ExportException : AnalyticsException
{
  public override ExportErrorCategory Category { get; }
  public override bool IsTransient { get; }
  
  public string ExportType { get; }
  public DateTime? ExportDate { get; }
  
  public ExportException(
    string message, 
    string exportType,
    ExportErrorCategory category = ExportErrorCategory.Unknown,
    bool isTransient = true,
    DateTime? exportDate = null,
    Exception? innerException = null)
    : base(message, "EXPORT_FAILED", innerException)
  {
    ExportType = exportType;
    ExportDate = exportDate;
    Category = category;
    IsTransient = isTransient;
    WithContext("export_type", exportType);
    if (exportDate.HasValue)
    {
      WithContext("export_date", exportDate.Value.ToString("yyyy-MM-dd"));
    }
  }
}

/// <summary>
/// Partial export failure exception
/// </summary>
public class PartialExportException : ExportException
{
  public int SuccessfulComponents { get; }
  public int FailedComponents { get; }
  public List<string> FailedComponentNames { get; }
  
  public PartialExportException(
    string message,
    string exportType,
    int successfulComponents,
    int failedComponents,
    List<string> failedComponentNames,
    DateTime? exportDate = null)
    : base(message, exportType, ExportErrorCategory.PartialFailure, isTransient: true, exportDate: exportDate)
  {
    SuccessfulComponents = successfulComponents;
    FailedComponents = failedComponents;
    FailedComponentNames = failedComponentNames;
    WithContext("successful_components", successfulComponents);
    WithContext("failed_components", failedComponents);
    WithContext("failed_component_names", string.Join(", ", failedComponentNames));
  }
}

/// <summary>
/// Export error categories for classification
/// </summary>
public enum ExportErrorCategory
{
  Unknown,
  Database,
  Storage,
  Network,
  Configuration,
  Authorization,
  Memory,
  CircuitBreaker,
  PartialFailure,
  Timeout,
  DataIntegrity,
  Serialization
}

/// <summary>
/// Helper class to wrap existing exceptions in the analytics exception hierarchy
/// </summary>
public static class ExceptionWrapper
{
  /// <summary>
  /// Wraps a generic exception in the appropriate analytics exception type
  /// </summary>
  public static AnalyticsException WrapException(Exception ex, string context = "")
  {
    // Check if already an AnalyticsException
    if (ex is AnalyticsException analyticsEx)
    {
      return analyticsEx;
    }
    
    // Map common exception types to analytics exceptions
    return ex switch
    {
      // Timeout exceptions
      TimeoutException timeoutEx => new NetworkTimeoutException(
        $"Operation timed out: {ex.Message}",
        TimeSpan.FromSeconds(30),
        timeoutEx),
      
      // Database exceptions (check common database exception types and sources)
      _ when ex.GetType().Name.Contains("Postgres") || ex.GetType().Name.Contains("Npgsql") || 
             ex.Source?.Contains("Npgsql") == true || ex.Source?.Contains("Postgres") == true ||
             (ex.Message.Contains("deadlock", StringComparison.OrdinalIgnoreCase) && ex.Source?.Contains("Npgsql") == true) =>
        ClassifyDatabaseException(ex),
      
      // Storage exceptions (check common storage exception types and sources)
      _ when ex.GetType().Name.Contains("S3") || ex.GetType().Name.Contains("Azure") || ex.GetType().Name.Contains("Storage") ||
             ex.Source?.Contains("S3") == true || ex.Source?.Contains("Azure") == true || ex.Source?.Contains("Storage") == true ||
             (ex.Message.Contains("quota", StringComparison.OrdinalIgnoreCase) && (ex.Source?.Contains("S3") == true || ex.Source?.Contains("Azure.Storage") == true)) ||
             (ex.Message.Contains("access denied", StringComparison.OrdinalIgnoreCase) && ex.Source?.Contains("S3") == true) =>
        ClassifyStorageException(ex),
      
      // Network exceptions
      System.Net.Http.HttpRequestException httpEx => new NetworkException(
        $"HTTP request failed: {httpEx.Message}",
        "HTTP_REQUEST_FAILED",
        httpEx),
      
      System.Net.Sockets.SocketException socketEx => new NetworkConnectivityException(
        $"Socket error: {socketEx.Message}",
        context,
        socketEx),
      
      // Authorization exceptions
      UnauthorizedAccessException unauthorizedEx => new AuthorizationException(
        $"Unauthorized access: {unauthorizedEx.Message}",
        context,
        innerException: unauthorizedEx),
      
      // Configuration exceptions
      ArgumentException argEx => new InvalidConfigurationException(
        $"Invalid argument: {argEx.Message}",
        argEx.ParamName ?? "unknown",
        null),
      
      // Memory exceptions
      OutOfMemoryException oomEx => new MemoryException(
        $"Out of memory: {oomEx.Message}",
        0,
        0,
        oomEx),
      
      // Default case
      _ => new ExportException(
        $"Unexpected error: {ex.Message}",
        context,
        ExportErrorCategory.Unknown,
        isTransient: true,
        innerException: ex)
    };
  }
  
  private static DatabaseException ClassifyDatabaseException(Exception ex)
  {
    var message = ex.Message.ToLowerInvariant();
    
    if (message.Contains("deadlock"))
    {
      return new DatabaseDeadlockException($"Database deadlock: {ex.Message}", ex);
    }
    
    if (message.Contains("timeout"))
    {
      return new DatabaseTimeoutException($"Database timeout: {ex.Message}", TimeSpan.FromSeconds(30), ex);
    }
    
    if (message.Contains("connection") || message.Contains("connect"))
    {
      return new DatabaseConnectionException($"Database connection failed: {ex.Message}", ex);
    }
    
    return new DatabaseException($"Database error: {ex.Message}", "DB_GENERIC", ex);
  }
  
  private static StorageException ClassifyStorageException(Exception ex)
  {
    var message = ex.Message.ToLowerInvariant();
    
    if (message.Contains("access denied") || message.Contains("forbidden") || message.Contains("unauthorized"))
    {
      return new StorageAccessDeniedException($"Storage access denied: {ex.Message}", "unknown", ex);
    }
    
    if (message.Contains("quota") || message.Contains("space"))
    {
      return new StorageQuotaExceededException($"Storage quota exceeded: {ex.Message}", 0, 0, ex);
    }
    
    if (message.Contains("unavailable") || message.Contains("service"))
    {
      return new StorageServiceUnavailableException($"Storage service unavailable: {ex.Message}", ex);
    }
    
    return new StorageException($"Storage error: {ex.Message}", "STORAGE_GENERIC", ex);
  }
}