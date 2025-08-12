using FluentValidation;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Comprehensive validator for AnalyticsOptions with production-ready validation rules
  /// </summary>
  public class AnalyticsOptionsValidator : AbstractValidator<AnalyticsOptions>
  {
    public AnalyticsOptionsValidator()
    {
      // Core feature enablement validation
      RuleFor(x => x.EnableEventStreamExport || x.EnableAggregateExport || x.EnableTimeSeriesExport)
        .Equal(true)
        .WithMessage("At least one export type (EventStream, Aggregate, or TimeSeries) must be enabled");

      // Storage validation
      RuleFor(x => x.Storage)
        .NotNull()
        .WithMessage("Storage configuration is required")
        .SetValidator(new StorageOptionsValidator());

      // Schedules validation
      RuleFor(x => x.Schedules)
        .Must(schedules => schedules.Any())
        .When(x => !x.EnableRealTimeExport)
        .WithMessage("At least one schedule must be configured when real-time export is disabled");

      RuleForEach(x => x.Schedules)
        .SetValidator(new ExportScheduleValidator());

      // Ensure unique schedule names
      RuleFor(x => x.Schedules)
        .Must(schedules => schedules.GroupBy(s => s.Name).All(g => g.Count() == 1))
        .WithMessage("Schedule names must be unique");

      // Real-time export validation
      When(x => x.EnableRealTimeExport, () =>
      {
        RuleFor(x => x.RealTimeExport)
          .NotNull()
          .WithMessage("RealTimeExport configuration is required when EnableRealTimeExport is true")
          .SetValidator(new RealTimeExportOptionsValidator());
      });

      // Performance validation
      RuleFor(x => x.Performance)
        .NotNull()
        .WithMessage("Performance configuration is required")
        .SetValidator(new PerformanceOptionsValidator());

      // Aggregate types validation
      RuleForEach(x => x.AggregateTypes)
        .Must(type => type.IsClass && !type.IsAbstract)
        .WithMessage("Aggregate types must be concrete classes");

      // Time series projections validation
      RuleForEach(x => x.TimeSeriesProjections)
        .Must(type => type.IsClass && !type.IsAbstract)
        .WithMessage("Time series projection types must be concrete classes");

      // Checkpoint compaction validation
      When(x => x.CheckpointCompaction.EnableCompaction, () =>
      {
        RuleFor(x => x.CheckpointCompaction.RetentionCount)
          .GreaterThan(0)
          .WithMessage("Checkpoint retention count must be greater than 0");

        RuleFor(x => x.CheckpointCompaction.CompactionInterval)
          .GreaterThan(TimeSpan.Zero)
          .WithMessage("Checkpoint compaction interval must be greater than zero");

        RuleFor(x => x.CheckpointCompaction.CompactionInterval)
          .GreaterThanOrEqualTo(TimeSpan.FromMinutes(1))
          .WithMessage("Checkpoint compaction interval should be at least 1 minute to avoid excessive overhead");
      });

      // Event filter validation
      When(x => x.EventFilter != null, () =>
      {
        RuleFor(x => x.EventFilter!)
          .SetValidator(new EventFilterConfigurationValidator());
      });

      // Aggregate export validation
      When(x => x.AggregateExport != null && x.EnableAggregateExport, () =>
      {
        RuleFor(x => x.AggregateExport!)
          .SetValidator(new AggregateExportOptionsValidator());
      });

      // Cross-validation rules
      RuleFor(x => x)
        .Must(ValidateScheduleFeatureAlignment)
        .WithMessage("Schedule export types must align with enabled features");
    }

    private static bool ValidateScheduleFeatureAlignment(AnalyticsOptions options)
    {
      foreach (var schedule in options.Schedules)
      {
        if (schedule.IncludeEventStreams && !options.EnableEventStreamExport)
          return false;
        if (schedule.IncludeAggregates && !options.EnableAggregateExport)
          return false;
        if (schedule.IncludeTimeSeries && !options.EnableTimeSeriesExport)
          return false;
      }
      return true;
    }
  }
}