using System.Text.Json;

namespace Critter.Analytics.Core.Configuration.Migration.Migrations
{
  /// <summary>
  /// Migration from v1.0.0 to v1.1.0 - adds real-time export configuration
  /// </summary>
  public class V1_1_0_Migration : IConfigurationMigration
  {
    public Version Version => new(1, 1, 0);
    public string Description => "Add real-time export configuration and performance settings";

    public bool CanMigrate(JsonDocument config)
    {
      return config.RootElement.TryGetProperty("Storage", out _);
    }

    public JsonDocument Migrate(JsonDocument previousConfig)
    {
      var options = new JsonWriterOptions
      {
        Indented = true
      };

      using var stream = new MemoryStream();
      using var writer = new Utf8JsonWriter(stream, options);

      writer.WriteStartObject();

      // Copy existing properties
      foreach (var property in previousConfig.RootElement.EnumerateObject())
      {
        property.WriteTo(writer);
      }

      // Add new properties for v1.1.0
      if (!previousConfig.RootElement.TryGetProperty("EnableRealTimeExport", out _))
      {
        writer.WriteBoolean("EnableRealTimeExport", false);
      }

      if (!previousConfig.RootElement.TryGetProperty("RealTimeExport", out _))
      {
        writer.WritePropertyName("RealTimeExport");
        writer.WriteStartObject();
        writer.WriteNumber("BufferSize", 10000);
        writer.WriteNumber("BatchSize", 1000);
        writer.WriteString("FlushInterval", "00:01:00");
        writer.WriteString("MaxBatchAge", "00:02:00");
        writer.WriteNumber("OptimalFileSize", 52428800); // 50MB
        writer.WriteNumber("MaxConcurrentWrites", 3);
        writer.WriteEndObject();
      }

      if (!previousConfig.RootElement.TryGetProperty("Performance", out _))
      {
        writer.WritePropertyName("Performance");
        writer.WriteStartObject();
        writer.WriteNumber("MaxParallelExports", 3);
        writer.WriteNumber("QueryBatchSize", 10000);
        writer.WriteBoolean("EnableCircuitBreaker", true);
        writer.WriteBoolean("EnableBackpressure", true);
        writer.WritePropertyName("CircuitBreaker");
        writer.WriteStartObject();
        writer.WriteNumber("FailureThreshold", 5);
        writer.WriteString("TimeoutDuration", "00:01:00");
        writer.WriteString("ResetTimeout", "00:05:00");
        writer.WriteString("SamplingDuration", "00:02:00");
        writer.WriteEndObject();
        writer.WritePropertyName("Backpressure");
        writer.WriteStartObject();
        writer.WriteNumber("ThresholdPercent", 80);
        writer.WriteString("CooldownPeriod", "00:01:00");
        writer.WriteNumber("MaxQueueSize", 100000);
        writer.WriteEndObject();
        writer.WriteEndObject();
      }

      // Update version
      writer.WriteString("SchemaVersion", "1.1.0");

      writer.WriteEndObject();

      writer.Flush();
      stream.Position = 0;

      return JsonDocument.Parse(stream);
    }
  }
}