using FluentValidation;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Configuration.Validation
{
  /// <summary>
  /// Validator for export schedule configuration with comprehensive scheduling rules
  /// </summary>
  public class ExportScheduleValidator : AbstractValidator<ExportSchedule>
  {
    public ExportScheduleValidator()
    {
      RuleFor(x => x.Name)
        .NotEmpty()
        .WithMessage("Schedule name is required")
        .MaximumLength(100)
        .WithMessage("Schedule name must not exceed 100 characters")
        .Matches(@"^[a-zA-Z0-9\-_]+$")
        .WithMessage("Schedule name can only contain alphanumeric characters, hyphens, and underscores");

      RuleFor(x => x.Type)
        .IsInEnum()
        .WithMessage("Export type must be either Full or Incremental");

      // Validate that exactly one scheduling mechanism is defined
      RuleFor(x => x)
        .Must(HasExactlyOneScheduleDefinition)
        .WithMessage("Exactly one scheduling mechanism must be defined (Interval, DailyAt, WeeklyOn, or MonthlyOnDay)");

      // Interval validation
      When(x => x.Interval.HasValue, () =>
      {
        RuleFor(x => x.Interval!.Value)
          .GreaterThan(TimeSpan.Zero)
          .WithMessage("Interval must be greater than zero")
          .LessThanOrEqualTo(TimeSpan.FromDays(30))
          .WithMessage("Interval cannot exceed 30 days");

        // Minimum intervals based on export type
        RuleFor(x => x.Interval!.Value)
          .GreaterThanOrEqualTo(TimeSpan.FromMinutes(1))
          .When(x => x.Type == ExportType.Incremental)
          .WithMessage("Incremental export interval must be at least 1 minute");

        RuleFor(x => x.Interval!.Value)
          .GreaterThanOrEqualTo(TimeSpan.FromMinutes(30))
          .When(x => x.Type == ExportType.Full)
          .WithMessage("Full export interval must be at least 30 minutes to avoid performance issues");
      });

      // Daily schedule validation
      When(x => x.DailyAt.HasValue, () =>
      {
        // TimeOnly validation is implicit, but we can add business rules
        RuleFor(x => x.DailyAt!.Value.Hour)
          .LessThan(24)
          .WithMessage("Daily schedule hour must be valid (0-23)");
      });

      // Weekly schedule validation
      When(x => x.WeeklyOn.HasValue, () =>
      {
        RuleFor(x => x.WeeklyOn!.Value)
          .IsInEnum()
          .WithMessage("Weekly schedule day must be a valid day of the week");
      });

      // Monthly schedule validation
      When(x => x.MonthlyOnDay.HasValue, () =>
      {
        RuleFor(x => x.MonthlyOnDay!.Value)
          .InclusiveBetween(1, 28) // Use 28 to avoid issues with February
          .WithMessage("Monthly schedule day must be between 1 and 28");
      });

      // Lookback window validation
      RuleFor(x => x.LookbackWindow)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Lookback window must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromDays(7))
        .WithMessage("Lookback window should not exceed 7 days to avoid performance issues");

      // Initial delay validation
      RuleFor(x => x.InitialDelay)
        .GreaterThanOrEqualTo(TimeSpan.Zero)
        .WithMessage("Initial delay cannot be negative")
        .LessThanOrEqualTo(TimeSpan.FromHours(24))
        .WithMessage("Initial delay should not exceed 24 hours");

      // Initial lookback validation
      RuleFor(x => x.InitialLookback)
        .GreaterThan(TimeSpan.Zero)
        .WithMessage("Initial lookback must be greater than zero")
        .LessThanOrEqualTo(TimeSpan.FromDays(365))
        .WithMessage("Initial lookback should not exceed 365 days");

      // Export type configuration validation
      RuleFor(x => x)
        .Must(x => x.IncludeEventStreams || x.IncludeAggregates || x.IncludeTimeSeries)
        .WithMessage("At least one export type must be included (EventStreams, Aggregates, or TimeSeries)");

      // Full export optimization recommendations
      When(x => x.Type == ExportType.Full, () =>
      {
        RuleFor(x => x.LookbackWindow)
          .LessThanOrEqualTo(TimeSpan.FromHours(1))
          .WithMessage("Full exports should use minimal lookback window for optimal performance")
          .WithSeverity(Severity.Warning);
      });

      // Incremental export validation
      When(x => x.Type == ExportType.Incremental, () =>
      {
        RuleFor(x => x.LookbackWindow)
          .GreaterThanOrEqualTo(x => x.Interval ?? TimeSpan.FromMinutes(5))
          .WithMessage("Lookback window should be at least as long as the export interval for incremental exports");
      });
    }

    private static bool HasExactlyOneScheduleDefinition(ExportSchedule schedule)
    {
      var definedSchedules = 0;

      if (schedule.Interval.HasValue) definedSchedules++;
      if (schedule.DailyAt.HasValue) definedSchedules++;
      if (schedule.WeeklyOn.HasValue) definedSchedules++;
      if (schedule.MonthlyOnDay.HasValue) definedSchedules++;

      return definedSchedules == 1;
    }
  }
}