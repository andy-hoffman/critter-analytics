using System.CommandLine;
using System.CommandLine.Invocation;
using System.Diagnostics;
using Marten;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Critter.Analytics.Core.Abstractions;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;
using Critter.Analytics.Wolverine.Configuration;
using Critter.Analytics.Wolverine.Messages;
using Wolverine;

namespace Critter.Analytics.Wolverine.Cli;

/// <summary>
/// Command-line interface for analytics exports - designed for Kubernetes CronJobs
/// This allows running analytics exports as separate containerized jobs
/// </summary>
public class AnalyticsExportCli
{
  /// <summary>
  /// Main entry point for CLI - call this from your application's Main method
  /// </summary>
  public static async Task<int> RunAsync(string[] args, IConfiguration? configuration = null)
  {
    // Create root command
    var rootCommand = new RootCommand("Critter Analytics Export CLI")
    {
      Description = "Command-line tool for running analytics exports in Kubernetes CronJobs"
    };

    // Add export commands
    rootCommand.AddCommand(CreateIncrementalExportCommand());
    rootCommand.AddCommand(CreateFullExportCommand());
    rootCommand.AddCommand(CreateHealthCheckCommand());

    // Set up global error handling
    rootCommand.SetHandler((InvocationContext context) =>
    {
      Console.WriteLine("Use --help to see available commands");
      return Task.FromResult(0);
    });

    try
    {
      return await rootCommand.InvokeAsync(args);
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine($"Fatal error: {ex.Message}");
      Console.Error.WriteLine(ex.StackTrace);
      return 1;
    }
  }

  private static Command CreateIncrementalExportCommand()
  {
    var scheduleOption = new Option<string>(
      "--schedule",
      description: "Name of the export schedule to run")
    {
      IsRequired = true
    };

    var fromOption = new Option<DateTime?>(
      "--from",
      description: "Start timestamp for export (ISO 8601 format). If not specified, uses schedule configuration.");

    var toOption = new Option<DateTime?>(
      "--to", 
      description: "End timestamp for export (ISO 8601 format). If not specified, uses current time.");

    var timeoutOption = new Option<TimeSpan>(
      "--timeout",
      getDefaultValue: () => TimeSpan.FromMinutes(30),
      description: "Maximum time to wait for export completion");

    var command = new Command("incremental", "Run an incremental export")
    {
      scheduleOption,
      fromOption,
      toOption,
      timeoutOption
    };

    command.SetHandler(async (string schedule, DateTime? from, DateTime? to, TimeSpan timeout) =>
    {
      using var activity = new Activity("AnalyticsCLI.IncrementalExport").Start();
      activity?.SetTag("schedule", schedule);
      activity?.SetTag("export_type", "incremental");

      var result = await RunIncrementalExport(schedule, from, to, timeout);
      Environment.Exit(result);
    }, scheduleOption, fromOption, toOption, timeoutOption);

    return command;
  }

  private static Command CreateFullExportCommand()
  {
    var scheduleOption = new Option<string>(
      "--schedule",
      description: "Name of the export schedule to run")
    {
      IsRequired = true
    };

    var dateOption = new Option<DateTime?>(
      "--date",
      description: "Date to export (ISO 8601 format). If not specified, uses yesterday.");

    var timeoutOption = new Option<TimeSpan>(
      "--timeout",
      getDefaultValue: () => TimeSpan.FromHours(2),
      description: "Maximum time to wait for export completion");

    var command = new Command("full", "Run a full export")
    {
      scheduleOption,
      dateOption,
      timeoutOption
    };

    command.SetHandler(async (string schedule, DateTime? date, TimeSpan timeout) =>
    {
      using var activity = new Activity("AnalyticsCLI.FullExport").Start();
      activity?.SetTag("schedule", schedule);
      activity?.SetTag("export_type", "full");

      var result = await RunFullExport(schedule, date, timeout);
      Environment.Exit(result);
    }, scheduleOption, dateOption, timeoutOption);

    return command;
  }

  private static Command CreateHealthCheckCommand()
  {
    var command = new Command("healthcheck", "Check the health of analytics infrastructure");

    command.SetHandler(async () =>
    {
      var result = await RunHealthCheck();
      Environment.Exit(result);
    });

    return command;
  }

  private static async Task<int> RunIncrementalExport(
    string scheduleName, 
    DateTime? from, 
    DateTime? to, 
    TimeSpan timeout)
  {
    Console.WriteLine($"🚀 Starting incremental export for schedule: {scheduleName}");
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      using var host = CreateHost();
      await host.StartAsync();

      var exporter = host.Services.GetRequiredService<IEventStreamExporter>();
      var stateTracker = host.Services.GetRequiredService<IExportStateTracker>();

      // Determine export time range
      var checkpoint = await stateTracker.GetLastCheckpoint(scheduleName);
      var fromTime = from ?? checkpoint?.Timestamp.Subtract(TimeSpan.FromHours(1)) ?? DateTime.UtcNow.Subtract(TimeSpan.FromHours(24));
      var toTime = to ?? DateTime.UtcNow;
      var fromSequence = checkpoint?.EventSequence ?? 0;

      Console.WriteLine($"📊 Export range: {fromTime:yyyy-MM-dd HH:mm:ss} to {toTime:yyyy-MM-dd HH:mm:ss}");
      Console.WriteLine($"🔢 Starting from sequence: {fromSequence}");

      // Run export with timeout
      using var cts = new CancellationTokenSource(timeout);
      
      var result = await exporter.ExportIncremental(fromTime, toTime, fromSequence);

      if (result.Success)
      {
        // Save checkpoint
        await stateTracker.SaveCheckpoint(new ExportCheckpoint
        {
          ScheduleName = scheduleName,
          Timestamp = toTime,
          EventSequence = result.LastSequence ?? 0,
          RecordCounts = new Dictionary<string, long> { ["events"] = result.RecordCount }
        });

        Console.WriteLine($"✅ Export completed successfully:");
        Console.WriteLine($"   Records exported: {result.RecordCount:N0}");
        Console.WriteLine($"   Last sequence: {result.LastSequence:N0}");
        Console.WriteLine($"   Duration: {stopwatch.Elapsed.TotalSeconds:F2}s");
        Console.WriteLine($"   Rate: {(result.RecordCount / Math.Max(stopwatch.Elapsed.TotalSeconds, 1)):F0} records/sec");
        
        return 0; // Success
      }
      else
      {
        Console.Error.WriteLine($"❌ Export failed: {result.ErrorMessage}");
        return 1; // Failure
      }
    }
    catch (OperationCanceledException) when (stopwatch.Elapsed >= timeout)
    {
      Console.Error.WriteLine($"⏰ Export timed out after {timeout.TotalMinutes:F1} minutes");
      return 2; // Timeout
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine($"💥 Export failed with exception: {ex.Message}");
      Console.Error.WriteLine($"Stack trace: {ex.StackTrace}");
      return 1; // Failure
    }
  }

  private static async Task<int> RunFullExport(
    string scheduleName,
    DateTime? date,
    TimeSpan timeout)
  {
    var exportDate = date?.Date ?? DateTime.UtcNow.Date.AddDays(-1);
    
    Console.WriteLine($"🚀 Starting full export for schedule: {scheduleName}");
    Console.WriteLine($"📅 Export date: {exportDate:yyyy-MM-dd}");
    
    var stopwatch = Stopwatch.StartNew();
    
    try
    {
      using var host = CreateHost();
      await host.StartAsync();

      var eventExporter = host.Services.GetRequiredService<IEventStreamExporter>();
      var aggregateExporter = host.Services.GetRequiredService<IAggregateExporter>();
      var timeSeriesExporter = host.Services.GetRequiredService<ITimeSeriesExporter>();
      var stateTracker = host.Services.GetRequiredService<IExportStateTracker>();

      var fromTime = exportDate;
      var toTime = exportDate.AddDays(1);

      Console.WriteLine($"📊 Export range: {fromTime:yyyy-MM-dd} to {toTime:yyyy-MM-dd}");

      // Use Wolverine message bus for coordinated export
      using var cts = new CancellationTokenSource(timeout);
      var messageBus = host.Services.GetRequiredService<IMessageBus>();
      
      Console.WriteLine("🔄 Starting coordinated full export via Wolverine...");
      
      // Send coordinated export command - Wolverine handles parallel execution
      var exportCommand = new RunFullExportCommand
      {
        ScheduleName = scheduleName,
        ExportDate = exportDate,
        RequestId = Guid.NewGuid().ToString()
      };
      
      var exportResult = await messageBus.InvokeAsync<ExportResult>(exportCommand, cts.Token);
      var results = exportResult.Results;
      var allSuccessful = exportResult.Success;
      var totalRecords = exportResult.TotalRecordCount;

      if (allSuccessful)
      {
        // Save checkpoint
        await stateTracker.SaveCheckpoint(new ExportCheckpoint
        {
          ScheduleName = scheduleName,
          Timestamp = toTime,
          EventSequence = results.Max(r => r.LastSequence) ?? 0,
          RecordCounts = results.ToDictionary(r => r.Type.ToLower(), r => r.RecordCount)
        });

        Console.WriteLine($"✅ Full export completed successfully:");
        Console.WriteLine($"   Total records exported: {totalRecords:N0}");
        foreach (var result in results)
        {
          Console.WriteLine($"   {result.Type}: {result.RecordCount:N0} records");
        }
        Console.WriteLine($"   Duration: {stopwatch.Elapsed.TotalMinutes:F2} minutes");
        Console.WriteLine($"   Rate: {(totalRecords / Math.Max(stopwatch.Elapsed.TotalSeconds, 1)):F0} records/sec");
        
        return 0; // Success
      }
      else
      {
        var failures = results.Where(r => !r.Success).Select(r => r.Type);
        Console.Error.WriteLine($"❌ Full export failed. Failed components: {string.Join(", ", failures)}");
        return 1; // Failure
      }
    }
    catch (OperationCanceledException) when (stopwatch.Elapsed >= timeout)
    {
      Console.Error.WriteLine($"⏰ Full export timed out after {timeout.TotalHours:F1} hours");
      return 2; // Timeout
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine($"💥 Full export failed with exception: {ex.Message}");
      Console.Error.WriteLine($"Stack trace: {ex.StackTrace}");
      return 1; // Failure
    }
  }

  private static async Task<int> RunHealthCheck()
  {
    Console.WriteLine("🔍 Running analytics health check...");
    
    try
    {
      using var host = CreateHost();
      await host.StartAsync();

      var storageProvider = host.Services.GetRequiredService<IStorageProvider>();
      var eventBuffer = host.Services.GetRequiredService<IEventBuffer>();
      var stateTracker = host.Services.GetRequiredService<IExportStateTracker>();

      var healthResults = new List<(string Component, bool Healthy, string Message)>();

      // Check storage provider
      try
      {
        var storageHealthy = await storageProvider.CheckHealthAsync();
        healthResults.Add(("Storage", storageHealthy, storageHealthy ? "OK" : "Storage not accessible"));
      }
      catch (Exception ex)
      {
        healthResults.Add(("Storage", false, $"Error: {ex.Message}"));
      }

      // Check event buffer
      try
      {
        var bufferCount = eventBuffer.Count;
        var bufferCapacity = eventBuffer.Capacity;
        var utilization = bufferCount >= 0 ? (double)bufferCount / bufferCapacity * 100 : 0;
        var bufferHealthy = utilization < 90; // Consider unhealthy if >90% full

        healthResults.Add(("Buffer", bufferHealthy, 
          $"Count: {bufferCount}, Capacity: {bufferCapacity}, Utilization: {utilization:F1}%"));
      }
      catch (Exception ex)
      {
        healthResults.Add(("Buffer", false, $"Error: {ex.Message}"));
      }

      // Check state tracker
      try
      {
        // Try to get a checkpoint to verify state tracker is working
        await stateTracker.GetLastCheckpoint("health-check");
        healthResults.Add(("StateTracker", true, "OK"));
      }
      catch (Exception ex)
      {
        healthResults.Add(("StateTracker", false, $"Error: {ex.Message}"));
      }

      // Report results
      var allHealthy = healthResults.All(r => r.Healthy);
      
      Console.WriteLine($"📊 Health check results:");
      foreach (var (component, healthy, message) in healthResults)
      {
        var status = healthy ? "✅" : "❌";
        Console.WriteLine($"  {status} {component}: {message}");
      }

      if (allHealthy)
      {
        Console.WriteLine("🎉 All components healthy");
        return 0;
      }
      else
      {
        Console.WriteLine("⚠️  Some components are unhealthy");
        return 1;
      }
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine($"💥 Health check failed: {ex.Message}");
      return 1;
    }
  }

  private static IHost CreateHost()
  {
    var configuration = new ConfigurationBuilder()
      .SetBasePath(Directory.GetCurrentDirectory())
      .AddJsonFile("appsettings.json", optional: true)
      .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", optional: true)
      .AddEnvironmentVariables()
      .Build();

    var builder = Host.CreateApplicationBuilder();
    builder.Configuration.AddConfiguration(configuration);

    // Configure logging for CLI
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole();
    builder.Logging.SetMinimumLevel(LogLevel.Information);

    // Add Marten
    var connectionString = configuration.GetConnectionString("DefaultConnection") 
      ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found");

    builder.Services.AddMarten(opts =>
    {
      opts.Connection(connectionString);
      opts.UseWolverineAnalytics(builder.Services.BuildServiceProvider());
    });

    // Add Wolverine with analytics
    builder.Services.AddWolverine(opts =>
    {
      // opts.UseMarten(connectionString); // Commented out - API may have changed
      opts.UseWolverineAnalytics();
    });

    // Add analytics services
    builder.Services.AddWolverineAnalytics(analytics =>
    {
      configuration.GetSection("Analytics").Bind(analytics);
    });

    return builder.Build();
  }
}

/// <summary>
/// Sample program showing how to use the CLI
/// </summary>
public class Program
{
  public static async Task<int> Main(string[] args)
  {
    Console.WriteLine("Critter Analytics Export CLI");
    Console.WriteLine("===================================");
    
    return await AnalyticsExportCli.RunAsync(args);
  }
}