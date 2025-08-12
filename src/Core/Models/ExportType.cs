namespace Critter.Analytics.Core.Models;

/// <summary>
/// Defines the type of export operation
/// </summary>
public enum ExportType
{
  /// <summary>
  /// Export all data within the specified time range
  /// </summary>
  Full,

  /// <summary>
  /// Export only data that has changed since the last export
  /// </summary>
  Incremental
}