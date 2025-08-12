using Marten;
using Marten.Events.Projections;
using Marten.Events;
using SampleApp.Domain;
using SampleApp.Services;
using Wolverine;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Core.Storage;
using Critter.Analytics.Wolverine.Handlers;
using Critter.Analytics.Wolverine.Messages;
using Microsoft.OpenApi.Models;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container
builder.Services.AddControllers()
  .AddJsonOptions(options =>
  {
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
  });

// Add Swagger/OpenAPI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
  c.SwaggerDoc("v1", new OpenApiInfo 
  { 
    Title = "Critter Analytics Sample App", 
    Version = "v1",
    Description = "Sample application demonstrating analytics export capabilities"
  });
});

// Configure connection string
var connectionString = builder.Configuration.GetConnectionString("Postgres") 
    ?? "Host=localhost;Port=5432;Database=analytics_sample;Username=postgres;Password=postgres";

// Configure Marten with analytics
builder.Services.AddMarten(opts =>
{
    opts.Connection(connectionString);
    opts.DatabaseSchemaName = "sample_app";
    
    // Register document schemas
    opts.Schema.For<Order>();
    opts.Schema.For<Customer>();
    opts.Schema.For<OrderSummary>();
    opts.Schema.For<CustomerSummary>();
    opts.Schema.For<DailyOrderMetrics>();
});

// Configure Wolverine with analytics scheduling
builder.Services.AddWolverine(opts =>
{
  // Configure durable messaging for export commands  
  opts.Policies.UseDurableLocalQueues();
  
  // Configure error handling policies for resilience
  // Note: Error handling policies can be configured here based on Wolverine's current API
  // For example:
  // opts.Policies.OnException<TimeoutException>().RetryTimes(3);
  // opts.Policies.OnException<InvalidOperationException>().Discard();
  
  // Discovery - find all handlers in current assembly
  opts.Discovery.IncludeAssembly(typeof(Program).Assembly);
});

// Add analytics services with the configuration
var analyticsOptions = new AnalyticsOptions
{
  EnableRealTimeExport = builder.Configuration.GetValue<bool>("Analytics:EnableRealTimeExport", true),
  TestMode = builder.Environment.IsDevelopment(),
  Storage = new StorageOptions
  {
    Provider = builder.Configuration.GetValue<StorageProvider>("Analytics:Storage:Provider", StorageProvider.LocalFileSystem),
    BasePath = builder.Configuration.GetValue<string>("Analytics:Storage:BasePath", "/tmp/analytics-export"),
    S3 = new S3StorageOptions
    {
      BucketName = builder.Configuration["Analytics:Storage:S3:BucketName"] ?? "analytics-export",
      Region = builder.Configuration["Analytics:Storage:S3:Region"] ?? "us-east-1"
    }
  },
  RealTimeExport = new RealTimeExportOptions
  {
    BufferSize = 50000,
    BatchSize = 5000,
    FlushInterval = TimeSpan.FromSeconds(30),
    MaxBatchAge = TimeSpan.FromMinutes(1),
    OptimalFileSize = 50 * 1024 * 1024, // 50MB
    MaxConcurrentWrites = 3
  }
};

builder.Services.AddSingleton(analyticsOptions);
builder.Services.AddAnalyticsServices(analyticsOptions);

// Add sample app services
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<SampleDataGenerator>();
builder.Services.AddScoped<AnalyticsQueryService>();

// Add health checks
builder.Services.AddHealthChecks()
  .AddNpgSql(builder.Configuration.GetConnectionString("Postgres") 
    ?? "Host=localhost;Port=5432;Database=analytics_sample;Username=postgres;Password=postgres")
  .AddTypeActivatedCheck<Critter.Analytics.Core.Monitoring.AnalyticsHealthCheck>("analytics");

// Add background service for continuous data generation in dev mode
if (builder.Environment.IsDevelopment())
{
  builder.Services.AddHostedService<DataGenerationBackgroundService>();
}

var app = builder.Build();

// Configure the HTTP request pipeline
if (app.Environment.IsDevelopment())
{
  app.UseSwagger();
  app.UseSwaggerUI(c =>
  {
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Analytics Sample App V1");
    c.RoutePrefix = string.Empty; // Serve Swagger UI at root
  });
}

app.MapControllers();
app.MapHealthChecks("/health");

// Initialize database and seed data
using (var scope = app.Services.CreateScope())
{
  var documentStore = scope.ServiceProvider.GetRequiredService<IDocumentStore>();
  
  // Apply database schema
  await documentStore.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
  
  // Seed initial data if in development
  if (app.Environment.IsDevelopment())
  {
    var dataGenerator = scope.ServiceProvider.GetRequiredService<SampleDataGenerator>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    
    logger.LogInformation("Seeding initial sample data...");
    await dataGenerator.GenerateCustomersAsync(100);
    await dataGenerator.GenerateEventsAsync(500);
    logger.LogInformation("Sample data seeding completed");
  }
  
  // Initialize analytics export schedules
  var messageBus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
  
  // Schedule an incremental export every 5 minutes
  var incrementalExport = new RunIncrementalExport
  {
    ScheduleName = "sample-incremental"
  };
  incrementalExport.FromTimestamp = DateTimeOffset.UtcNow.AddHours(-1);
  incrementalExport.ToTimestamp = DateTimeOffset.UtcNow;
  incrementalExport.CorrelationId = Guid.NewGuid().ToString();
  await messageBus.SendAsync(incrementalExport);
  
  // Schedule a full export to run daily at 2 AM
  var fullExport = new RunFullExport
  {
    ScheduleName = "sample-full-daily"
  };
  fullExport.FromTimestamp = DateTimeOffset.UtcNow.AddDays(-7);
  fullExport.ToTimestamp = DateTimeOffset.UtcNow;
  fullExport.CorrelationId = Guid.NewGuid().ToString();
  fullExport.IncludeAllTypes = true;
  await messageBus.ScheduleAsync(fullExport, DateTimeOffset.UtcNow.Date.AddDays(1).AddHours(2)); // Tomorrow at 2 AM
  
  var initLogger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
  initLogger.LogInformation("Analytics export schedules initialized");
}

app.Logger.LogInformation("Analytics Sample Application started");
app.Logger.LogInformation("Storage Provider: {Provider}", analyticsOptions.Storage.Provider);
app.Logger.LogInformation("Real-time Export: {Enabled}", analyticsOptions.EnableRealTimeExport);
app.Logger.LogInformation("Export Path: {Path}", analyticsOptions.Storage.BasePath);

app.Run();


// Background service for continuous data generation
public class DataGenerationBackgroundService : BackgroundService
{
  private readonly IServiceProvider _serviceProvider;
  private readonly ILogger<DataGenerationBackgroundService> _logger;
  
  public DataGenerationBackgroundService(
    IServiceProvider serviceProvider,
    ILogger<DataGenerationBackgroundService> logger)
  {
    _serviceProvider = serviceProvider;
    _logger = logger;
  }
  
  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    _logger.LogInformation("Data generation background service starting");
    
    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        using var scope = _serviceProvider.CreateScope();
        var generator = scope.ServiceProvider.GetRequiredService<SampleDataGenerator>();
        
        // Generate a small batch of events every minute
        await generator.GenerateEventsAsync(Random.Shared.Next(10, 50));
        
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error generating sample data");
        await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); // Back off on error
      }
    }
  }
}

// Note: RunIncrementalExport and RunFullExport are imported from Critter.Analytics.Wolverine.Messages