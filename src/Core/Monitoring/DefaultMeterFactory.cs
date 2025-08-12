using System.Diagnostics.Metrics;

namespace Critter.Analytics.Core.Monitoring;

/// <summary>
/// Simple default implementation of IMeterFactory for cases where OpenTelemetry isn't available
/// </summary>
internal class DefaultMeterFactory : IMeterFactory
{
  public Meter Create(MeterOptions options)
  {
    return new Meter(options.Name, options.Version, options.Tags, options.Scope);
  }

  public void Dispose()
  {
    // Nothing to dispose in the default implementation
  }
}