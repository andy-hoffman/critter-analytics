using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.RealTime;

namespace Critter.Analytics.Examples;

/// <summary>
/// Example showing how to properly configure Marten 8.6.0 event interception for analytics
/// </summary>
public static class EventInterceptionExample
{
  /// <summary>
  /// Configure services with proper Marten event listener registration
  /// </summary>
  public static void ConfigureServices(IServiceCollection services, string connectionString)
  {
    // Register analytics configuration
    services.Configure<AnalyticsOptions>(options =>
    {
      options.RealTimeExport.Enabled = true;
      options.RealTimeExport.BufferSize = 10000;
      options.RealTimeExport.BatchSize = 1000;
      options.RealTimeExport.FlushInterval = TimeSpan.FromMinutes(1);
    });

    // Register analytics services (event buffer, storage, etc.)
    // services.AddSingleton<IEventBuffer, YourEventBufferImplementation>();
    
    // Register the analytics event listener
    services.AddScoped<AnalyticsEventListener>();

    // Configure Marten with the analytics listener
    services.AddMarten(serviceProvider =>
    {
      var options = new StoreOptions();
      options.Connection(connectionString);
      
      // Enable event metadata tracking
      options.Events.MetadataConfig.CorrelationIdEnabled = true;
      options.Events.MetadataConfig.CausationIdEnabled = true;
      options.Events.MetadataConfig.HeadersEnabled = true;
      
      // Register the analytics listener
      var analyticsListener = serviceProvider.GetRequiredService<AnalyticsEventListener>();
      options.Listeners.Add(analyticsListener);
      
      return options;
    });

    // Register the real-time export background service
    services.AddHostedService<RealTimeExportService>();
  }

  /// <summary>
  /// Alternative configuration using factory pattern for listener registration
  /// </summary>
  public static void ConfigureWithFactory(IServiceCollection services, string connectionString)
  {
    services.Configure<AnalyticsOptions>(options =>
    {
      options.RealTimeExport.Enabled = true;
    });

    services.AddScoped<AnalyticsEventListener>();

    services.AddMarten(serviceProvider =>
    {
      var storeOptions = new StoreOptions();
      storeOptions.Connection(connectionString);
      
      // Configure event metadata
      storeOptions.Events.MetadataConfig.CorrelationIdEnabled = true;
      storeOptions.Events.MetadataConfig.CausationIdEnabled = true;
      storeOptions.Events.MetadataConfig.HeadersEnabled = true;

      return storeOptions;
    })
    .AddDocumentSessionListener<AnalyticsEventListener>();
  }
}

/// <summary>
/// Example event classes for testing
/// </summary>
public record UserRegistered(Guid UserId, string Email, string Name, DateTimeOffset RegisteredAt);

public record OrderPlaced(Guid OrderId, Guid UserId, decimal Amount, DateTimeOffset PlacedAt);

public record PaymentProcessed(Guid PaymentId, Guid OrderId, decimal Amount, string PaymentMethod);

/// <summary>
/// Example usage in a controller or service
/// </summary>
public class ExampleUsage
{
  private readonly IDocumentSession _session;
  private readonly ILogger<ExampleUsage> _logger;

  public ExampleUsage(IDocumentSession session, ILogger<ExampleUsage> logger)
  {
    _session = session;
    _logger = logger;
  }

  public async Task ProcessUserRegistration(Guid userId, string email, string name)
  {
    // Set correlation ID for tracking
    _session.SetHeader("correlation-id", Guid.NewGuid().ToString());
    _session.SetHeader("source", "user-service");

    // Append event to stream - this will be captured by AnalyticsEventListener
    _session.Events.Append(userId, new UserRegistered(userId, email, name, DateTimeOffset.UtcNow));
    
    await _session.SaveChangesAsync();
    
    _logger.LogInformation("User {UserId} registered - event will be exported to analytics", userId);
  }

  public async Task ProcessOrder(Guid userId, Guid orderId, decimal amount)
  {
    // Set tracking headers
    _session.SetHeader("correlation-id", Guid.NewGuid().ToString());
    _session.SetHeader("user-id", userId.ToString());

    // Multiple events in same transaction
    _session.Events.Append(orderId, new OrderPlaced(orderId, userId, amount, DateTimeOffset.UtcNow));
    
    var paymentId = Guid.NewGuid();
    _session.Events.Append(paymentId, new PaymentProcessed(paymentId, orderId, amount, "credit-card"));
    
    await _session.SaveChangesAsync();
    
    _logger.LogInformation("Order {OrderId} processed - events will be exported to analytics", orderId);
  }
}