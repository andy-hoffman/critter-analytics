using System.Text.Json;

namespace Critter.Analytics.Core.Configuration.Migration.Migrations
{
  /// <summary>
  /// Migration from v1.1.0 to v1.2.0 - adds event filtering and checkpoint compaction
  /// </summary>
  public class V1_2_0_Migration : IConfigurationMigration
  {
    public Version Version => new(1, 2, 0);
    public string Description => "Add event filtering and checkpoint compaction configuration";

    public bool CanMigrate(JsonDocument config)
    {
      // Check for v1.1.0 structure
      return config.RootElement.TryGetProperty("RealTimeExport", out _) &&
             config.RootElement.TryGetProperty("Performance", out _);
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
        if (property.Name == "SchemaVersion")
          continue; // We'll write this at the end

        property.WriteTo(writer);
      }

      // Add checkpoint compaction configuration
      if (!previousConfig.RootElement.TryGetProperty("CheckpointCompaction", out _))
      {
        writer.WritePropertyName("CheckpointCompaction");
        writer.WriteStartObject();
        writer.WriteBoolean("EnableCompaction", true);
        writer.WriteNumber("RetentionCount", 100);
        writer.WriteString("CompactionInterval", "01:00:00"); // 1 hour
        writer.WriteEndObject();
      }

      // Add event filter configuration (nullable, so not included by default)
      if (!previousConfig.RootElement.TryGetProperty("EventFilter", out _))
      {
        // Don't add EventFilter by default - it's nullable
      }

      // Add aggregate export configuration (nullable)
      if (!previousConfig.RootElement.TryGetProperty("AggregateExport", out _))
      {
        // Don't add AggregateExport by default - it's nullable
      }

      // Add export enablement flags if missing
      if (!previousConfig.RootElement.TryGetProperty("EnableEventStreamExport", out _))
      {
        writer.WriteBoolean("EnableEventStreamExport", true);
      }

      if (!previousConfig.RootElement.TryGetProperty("EnableAggregateExport", out _))
      {
        writer.WriteBoolean("EnableAggregateExport", true);
      }

      if (!previousConfig.RootElement.TryGetProperty("EnableTimeSeriesExport", out _))
      {
        writer.WriteBoolean("EnableTimeSeriesExport", true);
      }

      if (!previousConfig.RootElement.TryGetProperty("TrackExportState", out _))
      {
        writer.WriteBoolean("TrackExportState", true);
      }

      // Update version
      writer.WriteString("SchemaVersion", "1.2.0");

      writer.WriteEndObject();

      writer.Flush();
      stream.Position = 0;

      return JsonDocument.Parse(stream);
    }
  }
}