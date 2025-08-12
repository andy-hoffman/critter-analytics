using System;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.Core.Configuration
{
  public class ScheduleBuilder
  {
    private readonly ExportSchedule _schedule;
    
    public ScheduleBuilder(string name)
    {
      if (string.IsNullOrWhiteSpace(name))
        throw new ArgumentException("Schedule name cannot be null or empty", nameof(name));
      
      _schedule = new ExportSchedule { Name = name };
    }
    
    public ScheduleBuilder AsIncremental()
    {
      _schedule.Type = ExportType.Incremental;
      return this;
    }
    
    public ScheduleBuilder AsFull()
    {
      _schedule.Type = ExportType.Full;
      return this;
    }
    
    public ScheduleBuilder Every(TimeSpan interval)
    {
      if (interval <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be positive");
      
      _schedule.Interval = interval;
      return this;
    }
    
    public ScheduleBuilder At(TimeOnly time)
    {
      _schedule.DailyAt = time;
      return this;
    }
    
    public ScheduleBuilder At(int hour, int minute = 0)
    {
      if (hour < 0 || hour > 23)
        throw new ArgumentOutOfRangeException(nameof(hour), "Hour must be between 0 and 23");
      
      if (minute < 0 || minute > 59)
        throw new ArgumentOutOfRangeException(nameof(minute), "Minute must be between 0 and 59");
      
      _schedule.DailyAt = new TimeOnly(hour, minute);
      return this;
    }
    
    public ScheduleBuilder WeeklyOn(DayOfWeek dayOfWeek)
    {
      _schedule.WeeklyOn = dayOfWeek;
      return this;
    }
    
    public ScheduleBuilder MonthlyOnDay(int dayOfMonth)
    {
      if (dayOfMonth < 1 || dayOfMonth > 31)
        throw new ArgumentOutOfRangeException(nameof(dayOfMonth), "Day of month must be between 1 and 31");
      
      _schedule.MonthlyOnDay = dayOfMonth;
      return this;
    }
    
    public ScheduleBuilder WithLookback(TimeSpan lookback)
    {
      if (lookback < TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(lookback), "Lookback cannot be negative");
      
      _schedule.LookbackWindow = lookback;
      return this;
    }
    
    public ScheduleBuilder WithInitialDelay(TimeSpan delay)
    {
      if (delay < TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(delay), "Initial delay cannot be negative");
      
      _schedule.InitialDelay = delay;
      return this;
    }
    
    public ScheduleBuilder WithInitialLookback(TimeSpan lookback)
    {
      if (lookback <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(lookback), "Initial lookback must be positive");
      
      _schedule.InitialLookback = lookback;
      return this;
    }
    
    public ScheduleBuilder IncludeEventStreams(bool include = true)
    {
      _schedule.IncludeEventStreams = include;
      return this;
    }
    
    public ScheduleBuilder IncludeAggregates(bool include = true)
    {
      _schedule.IncludeAggregates = include;
      return this;
    }
    
    public ScheduleBuilder IncludeTimeSeries(bool include = true)
    {
      _schedule.IncludeTimeSeries = include;
      return this;
    }
    
    public ScheduleBuilder IncludeAll()
    {
      _schedule.IncludeEventStreams = true;
      _schedule.IncludeAggregates = true;
      _schedule.IncludeTimeSeries = true;
      return this;
    }
    
    public ScheduleBuilder IncludeNone()
    {
      _schedule.IncludeEventStreams = false;
      _schedule.IncludeAggregates = false;
      _schedule.IncludeTimeSeries = false;
      return this;
    }
    
    public ExportSchedule Build()
    {
      _schedule.Validate();
      return _schedule;
    }
  }
}