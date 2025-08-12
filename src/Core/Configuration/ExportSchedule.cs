using System;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Configuration
{
  public class ExportSchedule
  {
    public string Name { get; set; } = string.Empty;
    
    public ExportType Type { get; set; } = ExportType.Incremental;
    
    public string? CronExpression { get; set; }
    
    public TimeSpan? Interval { get; set; }
    
    public TimeOnly? DailyAt { get; set; }
    
    public DayOfWeek? WeeklyOn { get; set; }
    
    public int? MonthlyOnDay { get; set; }
    
    public TimeSpan LookbackWindow { get; set; } = TimeSpan.FromHours(1);
    
    public TimeSpan InitialDelay { get; set; } = TimeSpan.Zero;
    
    public TimeSpan InitialLookback { get; set; } = TimeSpan.FromDays(1);
    
    public bool IncludeEventStreams { get; set; } = true;
    
    public bool IncludeAggregates { get; set; } = true;
    
    public bool IncludeTimeSeries { get; set; } = true;
    
    public DateTime GetNextOccurrence(DateTime? from = null)
    {
      var now = from ?? DateTime.UtcNow;
      
      if (Interval.HasValue)
      {
        return now.Add(Interval.Value);
      }
      
      if (WeeklyOn.HasValue)
      {
        var targetTime = DailyAt?.ToTimeSpan() ?? TimeSpan.Zero;
        var daysUntil = ((int)WeeklyOn.Value - (int)now.DayOfWeek + 7) % 7;
        var nextOccurrence = now.Date.AddDays(daysUntil).Add(targetTime);
        
        // If it's the same day and we haven't passed the time, return today
        if (daysUntil == 0 && nextOccurrence > now)
          return nextOccurrence;
        
        // Otherwise, return next week
        return now.Date.AddDays(daysUntil == 0 ? 7 : daysUntil).Add(targetTime);
      }
      
      if (MonthlyOnDay.HasValue)
      {
        var targetTime = DailyAt?.ToTimeSpan() ?? TimeSpan.Zero;
        var targetDay = MonthlyOnDay.Value;
        var daysInCurrentMonth = DateTime.DaysInMonth(now.Year, now.Month);
        
        // Adjust target day if it's beyond the current month
        var currentMonthTargetDay = targetDay > daysInCurrentMonth ? daysInCurrentMonth : targetDay;
        
        var nextInCurrentMonth = new DateTime(now.Year, now.Month, currentMonthTargetDay).Add(targetTime);
        
        if (nextInCurrentMonth > now)
          return nextInCurrentMonth;
        
        // Move to next month
        var nextMonth = now.AddMonths(1);
        var daysInNextMonth = DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month);
        var nextMonthTargetDay = targetDay > daysInNextMonth ? daysInNextMonth : targetDay;
        
        return new DateTime(nextMonth.Year, nextMonth.Month, nextMonthTargetDay).Add(targetTime);
      }
      
      if (DailyAt.HasValue)
      {
        var next = now.Date.Add(DailyAt.Value.ToTimeSpan());
        return next > now ? next : next.AddDays(1);
      }
      
      throw new InvalidOperationException("No valid schedule configuration found. Must specify Interval, DailyAt, WeeklyOn, or MonthlyOnDay.");
    }
    
    public void Validate()
    {
      if (string.IsNullOrWhiteSpace(Name))
        throw new ArgumentException("Schedule name cannot be null or empty", nameof(Name));
      
      var scheduleOptionsSet = 0;
      if (Interval.HasValue) scheduleOptionsSet++;
      if (DailyAt.HasValue) scheduleOptionsSet++;
      if (WeeklyOn.HasValue) scheduleOptionsSet++;
      if (MonthlyOnDay.HasValue) scheduleOptionsSet++;
      
      if (scheduleOptionsSet == 0)
        throw new InvalidOperationException("Must specify at least one schedule option: Interval, DailyAt, WeeklyOn, or MonthlyOnDay");
      
      // Valid combinations: single options, WeeklyOn+DailyAt, or MonthlyOnDay+DailyAt
      if (scheduleOptionsSet > 2)
        throw new InvalidOperationException("Cannot specify more than two schedule options");
      
      if (scheduleOptionsSet == 2)
      {
        var hasValidCombination = 
          (WeeklyOn.HasValue && DailyAt.HasValue) || 
          (MonthlyOnDay.HasValue && DailyAt.HasValue);
          
        if (!hasValidCombination)
          throw new InvalidOperationException("Multiple schedule options are only allowed for WeeklyOn with DailyAt, or MonthlyOnDay with DailyAt");
      }
      
      if (Interval.HasValue && Interval.Value <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(Interval), "Interval must be positive");
      
      if (MonthlyOnDay.HasValue && (MonthlyOnDay.Value < 1 || MonthlyOnDay.Value > 31))
        throw new ArgumentOutOfRangeException(nameof(MonthlyOnDay), "MonthlyOnDay must be between 1 and 31");
      
      if (LookbackWindow < TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(LookbackWindow), "LookbackWindow cannot be negative");
      
      if (InitialDelay < TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(InitialDelay), "InitialDelay cannot be negative");
      
      if (InitialLookback <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(InitialLookback), "InitialLookback must be positive");
    }
  }
}