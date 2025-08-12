using System.Globalization;
using System.Text;

namespace Critter.Analytics.Core.Writers;

/// <summary>
/// Interface for determining partition paths for Parquet files
/// </summary>
public interface IPartitionStrategy
{
  /// <summary>
  /// Generate a partition path for the given partition information
  /// </summary>
  /// <param name="partitionInfo">Partition information</param>
  /// <returns>Relative path for the partition</returns>
  string GetPartitionPath(PartitionInfo partitionInfo);

  /// <summary>
  /// Generate a file name for the partition
  /// </summary>
  /// <param name="partitionInfo">Partition information</param>
  /// <param name="sequenceNumber">Optional sequence number for uniqueness</param>
  /// <returns>File name with .parquet extension</returns>
  string GetFileName(PartitionInfo partitionInfo, int? sequenceNumber = null);

  /// <summary>
  /// Parse partition information from a path
  /// </summary>
  /// <param name="path">Partition path to parse</param>
  /// <returns>Parsed partition information if successful</returns>
  PartitionInfo? ParsePartitionPath(string path);

  /// <summary>
  /// Generate a partition path for event data
  /// </summary>
  /// <param name="timestamp">Event timestamp</param>
  /// <param name="eventType">Type of event</param>
  /// <param name="streamType">Type of stream</param>
  /// <returns>Relative path for the partition</returns>
  string GetPartitionPath(DateTimeOffset timestamp, string eventType, string? streamType = null);
}

/// <summary>
/// Default partition strategy with configurable patterns
/// </summary>
public class DefaultPartitionStrategy : IPartitionStrategy
{
  private readonly PartitionConfig _config;

  public DefaultPartitionStrategy(PartitionConfig? config = null)
  {
    _config = config ?? PartitionConfig.Default;
  }

  public string GetPartitionPath(PartitionInfo partitionInfo)
  {
    var pathBuilder = new StringBuilder();
    var timestamp = partitionInfo.Timestamp;

    foreach (var element in _config.PathElements)
    {
      if (pathBuilder.Length > 0)
        pathBuilder.Append('/');

      var value = element switch
      {
        PartitionElement.EventType => SanitizePathComponent(partitionInfo.EventType),
        PartitionElement.Year => timestamp.Year.ToString("D4"),
        PartitionElement.Month => timestamp.Month.ToString("D2"),
        PartitionElement.Day => timestamp.Day.ToString("D2"),
        PartitionElement.Hour => timestamp.Hour.ToString("D2"),
        PartitionElement.YearMonth => $"{timestamp.Year:D4}-{timestamp.Month:D2}",
        PartitionElement.Date => timestamp.ToString("yyyy-MM-dd"),
        PartitionElement.HourPartition => timestamp.Hour.ToString("D2"),
        _ => throw new ArgumentException($"Unknown partition element: {element}")
      };

      if (_config.UseHiveStyle && IsHiveStyleElement(element))
      {
        var key = GetHiveStyleKey(element);
        pathBuilder.Append($"{key}={value}");
      }
      else
      {
        pathBuilder.Append(value);
      }
    }

    // Add custom partitions
    foreach (var (key, value) in partitionInfo.CustomPartitions.OrderBy(kv => kv.Key))
    {
      if (pathBuilder.Length > 0)
        pathBuilder.Append('/');

      if (_config.UseHiveStyle)
      {
        pathBuilder.Append($"{SanitizePathComponent(key)}={SanitizePathComponent(value)}");
      }
      else
      {
        pathBuilder.Append($"{SanitizePathComponent(key)}-{SanitizePathComponent(value)}");
      }
    }

    return pathBuilder.ToString();
  }

  public string GetFileName(PartitionInfo partitionInfo, int? sequenceNumber = null)
  {
    var nameBuilder = new StringBuilder();

    // Add file prefix
    if (!string.IsNullOrEmpty(partitionInfo.FilePrefix))
    {
      nameBuilder.Append(SanitizeFileName(partitionInfo.FilePrefix));
      nameBuilder.Append('_');
    }

    // Add timestamp component
    var timestamp = partitionInfo.Timestamp;
    nameBuilder.Append($"{timestamp:yyyyMMdd_HHmm}");

    // Add event type if not already in path
    if (!_config.PathElements.Contains(PartitionElement.EventType))
    {
      nameBuilder.Append('_');
      nameBuilder.Append(SanitizeFileName(partitionInfo.EventType));
    }

    // Add sequence number for uniqueness
    if (sequenceNumber.HasValue)
    {
      nameBuilder.Append($"_{sequenceNumber.Value:D6}");
    }
    else
    {
      // Use timestamp ticks for uniqueness
      nameBuilder.Append($"_{timestamp.Ticks:X}");
    }

    // Add file suffix
    if (!string.IsNullOrEmpty(partitionInfo.FileSuffix))
    {
      nameBuilder.Append('_');
      nameBuilder.Append(SanitizeFileName(partitionInfo.FileSuffix));
    }

    nameBuilder.Append(".parquet");
    return nameBuilder.ToString();
  }

  public PartitionInfo? ParsePartitionPath(string path)
  {
    try
    {
      var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
      var partitionDict = new Dictionary<string, string>();
      var customPartitions = new Dictionary<string, string>();

      string? eventType = null;
      DateTimeOffset? timestamp = null;

      foreach (var part in parts)
      {
        if (_config.UseHiveStyle && part.Contains('='))
        {
          var keyValue = part.Split('=', 2);
          if (keyValue.Length == 2)
          {
            var key = keyValue[0];
            var value = keyValue[1];
            partitionDict[key] = value;

            // Handle known partition keys
            if (key == "event_type")
              eventType = value;
            else if (!IsKnownPartitionKey(key))
              customPartitions[key] = value;
          }
        }
        else
        {
          // Non-Hive style parsing - more complex logic would be needed
          // For now, just use the first part as event type
          if (eventType == null)
            eventType = part;
        }
      }

      // Try to reconstruct timestamp from partition components
      if (timestamp == null)
      {
        timestamp = TryReconstructTimestamp(partitionDict);
      }

      if (eventType != null && timestamp.HasValue)
      {
        return new PartitionInfo
        {
          EventType = eventType,
          Timestamp = timestamp.Value,
          CustomPartitions = customPartitions
        };
      }

      return null;
    }
    catch
    {
      return null;
    }
  }

  public string GetPartitionPath(DateTimeOffset timestamp, string eventType, string? streamType = null)
  {
    var partitionInfo = new PartitionInfo
    {
      EventType = eventType,
      Timestamp = timestamp
    };
    
    if (!string.IsNullOrEmpty(streamType))
    {
      partitionInfo.CustomPartitions["stream_type"] = streamType;
    }
    
    return GetPartitionPath(partitionInfo);
  }

  private DateTimeOffset? TryReconstructTimestamp(Dictionary<string, string> partitionDict)
  {
    try
    {
      var year = GetIntValue(partitionDict, "year") ?? DateTime.Now.Year;
      var month = GetIntValue(partitionDict, "month") ?? 1;
      var day = GetIntValue(partitionDict, "day") ?? 1;
      var hour = GetIntValue(partitionDict, "hour") ?? 0;

      return new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero);
    }
    catch
    {
      return null;
    }
  }

  private int? GetIntValue(Dictionary<string, string> dict, string key)
  {
    if (dict.TryGetValue(key, out var value) && int.TryParse(value, out var intValue))
      return intValue;
    return null;
  }

  private bool IsHiveStyleElement(PartitionElement element)
  {
    return element is PartitionElement.EventType or PartitionElement.Year or PartitionElement.Month or PartitionElement.Day or PartitionElement.Hour or PartitionElement.HourPartition;
  }

  private string GetHiveStyleKey(PartitionElement element)
  {
    return element switch
    {
      PartitionElement.Year => "year",
      PartitionElement.Month => "month", 
      PartitionElement.Day => "day",
      PartitionElement.Hour => "hour",
      PartitionElement.HourPartition => "hour",
      PartitionElement.EventType => "event_type",
      _ => element.ToString().ToLowerInvariant()
    };
  }

  private bool IsKnownPartitionKey(string key)
  {
    return key is "year" or "month" or "day" or "hour" or "event_type";
  }

  private string SanitizePathComponent(string input)
  {
    if (string.IsNullOrEmpty(input))
      return "unknown";

    // Replace invalid path characters
    var sanitized = input
      .Replace('\\', '_')
      .Replace(':', '_')
      .Replace('*', '_')
      .Replace('?', '_')
      .Replace('\"', '_')
      .Replace('<', '_')
      .Replace('>', '_')
      .Replace('|', '_')
      .Replace(' ', '_')
      .ToLowerInvariant();

    return string.IsNullOrEmpty(sanitized) ? "unknown" : sanitized;
  }

  private string SanitizeFileName(string input)
  {
    if (string.IsNullOrEmpty(input))
      return "unknown";

    // More restrictive sanitization for file names, convert hyphens to underscores
    var sanitized = new StringBuilder();
    foreach (var c in input)
    {
      if (char.IsLetterOrDigit(c))
        sanitized.Append(char.ToLowerInvariant(c));
      else if (c == '-' || c == '_' || char.IsWhiteSpace(c))
        sanitized.Append('_');
      else
        sanitized.Append('_');
    }

    return sanitized.Length == 0 ? "unknown" : sanitized.ToString();
  }
}

/// <summary>
/// Configuration for partition strategy
/// </summary>
public class PartitionConfig
{
  /// <summary>
  /// Elements to include in the partition path
  /// </summary>
  public List<PartitionElement> PathElements { get; init; } = new();

  /// <summary>
  /// Use Hive-style partitioning (key=value format)
  /// </summary>
  public bool UseHiveStyle { get; init; } = true;

  /// <summary>
  /// Default configuration with date and event type partitioning
  /// </summary>
  public static PartitionConfig Default => new()
  {
    PathElements = new List<PartitionElement>
    {
      PartitionElement.EventType,
      PartitionElement.Year,
      PartitionElement.Month,
      PartitionElement.Day,
      PartitionElement.Hour
    },
    UseHiveStyle = true
  };

  /// <summary>
  /// Configuration for hourly partitioning by event type
  /// </summary>
  public static PartitionConfig HourlyByEventType => new()
  {
    PathElements = new List<PartitionElement>
    {
      PartitionElement.EventType,
      PartitionElement.Date,
      PartitionElement.HourPartition
    },
    UseHiveStyle = true
  };

  /// <summary>
  /// Configuration for daily partitioning by event type
  /// </summary>
  public static PartitionConfig DailyByEventType => new()
  {
    PathElements = new List<PartitionElement>
    {
      PartitionElement.EventType,
      PartitionElement.Date
    },
    UseHiveStyle = true
  };

  /// <summary>
  /// Simple configuration without Hive-style naming
  /// </summary>
  public static PartitionConfig Simple => new()
  {
    PathElements = new List<PartitionElement>
    {
      PartitionElement.EventType,
      PartitionElement.YearMonth,
      PartitionElement.Day
    },
    UseHiveStyle = false
  };
}

/// <summary>
/// Elements that can be used in partition paths
/// </summary>
public enum PartitionElement
{
  /// <summary>
  /// Event type name
  /// </summary>
  EventType,

  /// <summary>
  /// Year (YYYY)
  /// </summary>
  Year,

  /// <summary>
  /// Month (MM)
  /// </summary>
  Month,

  /// <summary>
  /// Day (DD)
  /// </summary>
  Day,

  /// <summary>
  /// Hour (HH)
  /// </summary>
  Hour,

  /// <summary>
  /// Year-Month combination (YYYY-MM)
  /// </summary>
  YearMonth,

  /// <summary>
  /// Full date (YYYY-MM-DD)
  /// </summary>
  Date,

  /// <summary>
  /// Hour partition in Hive style (hour=HH)
  /// </summary>
  HourPartition
}