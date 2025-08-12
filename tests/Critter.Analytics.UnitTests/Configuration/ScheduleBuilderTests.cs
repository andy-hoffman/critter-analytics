using System;
using Xunit;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Configuration
{
  public class ScheduleBuilderTests
  {
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void Constructor_WithInvalidName_ThrowsException(string name)
    {
      Assert.Throws<ArgumentException>(() => new ScheduleBuilder(name));
    }
    
    [Fact]
    public void Constructor_WithValidName_SetsName()
    {
      var builder = new ScheduleBuilder("test-schedule");
      var schedule = builder.Every(TimeSpan.FromHours(1)).Build();
      
      Assert.Equal("test-schedule", schedule.Name);
    }
    
    [Fact]
    public void AsIncremental_SetsType()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .AsIncremental()
        .Every(TimeSpan.FromHours(1))
        .Build();
      
      Assert.Equal(ExportType.Incremental, schedule.Type);
    }
    
    [Fact]
    public void AsFull_SetsType()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .AsFull()
        .Every(TimeSpan.FromHours(1))
        .Build();
      
      Assert.Equal(ExportType.Full, schedule.Type);
    }
    
    [Fact]
    public void Every_WithValidInterval_SetsInterval()
    {
      var builder = new ScheduleBuilder("test");
      var interval = TimeSpan.FromHours(2);
      var schedule = builder
        .Every(interval)
        .Build();
      
      Assert.Equal(interval, schedule.Interval);
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Every_WithInvalidInterval_ThrowsException(int hours)
    {
      var builder = new ScheduleBuilder("test");
      var interval = TimeSpan.FromHours(hours);
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.Every(interval));
    }
    
    [Fact]
    public void At_WithTimeOnly_SetsDailyAt()
    {
      var builder = new ScheduleBuilder("test");
      var time = new TimeOnly(14, 30);
      var schedule = builder
        .At(time)
        .Build();
      
      Assert.Equal(time, schedule.DailyAt);
    }
    
    [Fact]
    public void At_WithHourAndMinute_SetsDailyAt()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .At(9, 15)
        .Build();
      
      Assert.Equal(new TimeOnly(9, 15), schedule.DailyAt);
    }
    
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(24, 0)]
    [InlineData(12, -1)]
    [InlineData(12, 60)]
    public void At_WithInvalidTime_ThrowsException(int hour, int minute)
    {
      var builder = new ScheduleBuilder("test");
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.At(hour, minute));
    }
    
    [Fact]
    public void WeeklyOn_SetsWeeklyOn()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .WeeklyOn(DayOfWeek.Friday)
        .Build();
      
      Assert.Equal(DayOfWeek.Friday, schedule.WeeklyOn);
    }
    
    [Fact]
    public void MonthlyOnDay_WithValidDay_SetsMonthlyOnDay()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .MonthlyOnDay(15)
        .Build();
      
      Assert.Equal(15, schedule.MonthlyOnDay);
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(-1)]
    public void MonthlyOnDay_WithInvalidDay_ThrowsException(int day)
    {
      var builder = new ScheduleBuilder("test");
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.MonthlyOnDay(day));
    }
    
    [Fact]
    public void WithLookback_WithValidTimeSpan_SetsLookbackWindow()
    {
      var builder = new ScheduleBuilder("test");
      var lookback = TimeSpan.FromMinutes(30);
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .WithLookback(lookback)
        .Build();
      
      Assert.Equal(lookback, schedule.LookbackWindow);
    }
    
    [Fact]
    public void WithLookback_WithNegativeTimeSpan_ThrowsException()
    {
      var builder = new ScheduleBuilder("test");
      var lookback = TimeSpan.FromMinutes(-1);
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithLookback(lookback));
    }
    
    [Fact]
    public void WithInitialDelay_WithValidTimeSpan_SetsInitialDelay()
    {
      var builder = new ScheduleBuilder("test");
      var delay = TimeSpan.FromMinutes(10);
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .WithInitialDelay(delay)
        .Build();
      
      Assert.Equal(delay, schedule.InitialDelay);
    }
    
    [Fact]
    public void WithInitialDelay_WithNegativeTimeSpan_ThrowsException()
    {
      var builder = new ScheduleBuilder("test");
      var delay = TimeSpan.FromMinutes(-1);
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithInitialDelay(delay));
    }
    
    [Fact]
    public void WithInitialLookback_WithValidTimeSpan_SetsInitialLookback()
    {
      var builder = new ScheduleBuilder("test");
      var lookback = TimeSpan.FromDays(7);
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .WithInitialLookback(lookback)
        .Build();
      
      Assert.Equal(lookback, schedule.InitialLookback);
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WithInitialLookback_WithInvalidTimeSpan_ThrowsException(int hours)
    {
      var builder = new ScheduleBuilder("test");
      var lookback = TimeSpan.FromHours(hours);
      
      Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithInitialLookback(lookback));
    }
    
    [Fact]
    public void IncludeEventStreams_SetsFlag()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .IncludeEventStreams(false)
        .Build();
      
      Assert.False(schedule.IncludeEventStreams);
    }
    
    [Fact]
    public void IncludeAggregates_SetsFlag()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .IncludeAggregates(false)
        .Build();
      
      Assert.False(schedule.IncludeAggregates);
    }
    
    [Fact]
    public void IncludeTimeSeries_SetsFlag()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .IncludeTimeSeries(false)
        .Build();
      
      Assert.False(schedule.IncludeTimeSeries);
    }
    
    [Fact]
    public void IncludeAll_SetsAllFlags()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .IncludeNone()
        .IncludeAll()
        .Build();
      
      Assert.True(schedule.IncludeEventStreams);
      Assert.True(schedule.IncludeAggregates);
      Assert.True(schedule.IncludeTimeSeries);
    }
    
    [Fact]
    public void IncludeNone_ClearsAllFlags()
    {
      var builder = new ScheduleBuilder("test");
      var schedule = builder
        .Every(TimeSpan.FromHours(1))
        .IncludeNone()
        .Build();
      
      Assert.False(schedule.IncludeEventStreams);
      Assert.False(schedule.IncludeAggregates);
      Assert.False(schedule.IncludeTimeSeries);
    }
    
    [Fact]
    public void FluentChaining_WorksCorrectly()
    {
      var builder = new ScheduleBuilder("complex-schedule");
      var schedule = builder
        .AsIncremental()
        .Every(TimeSpan.FromMinutes(30))
        .WithLookback(TimeSpan.FromMinutes(10))
        .WithInitialDelay(TimeSpan.FromMinutes(5))
        .WithInitialLookback(TimeSpan.FromHours(24))
        .IncludeEventStreams()
        .IncludeAggregates(false)
        .IncludeTimeSeries()
        .Build();
      
      Assert.Equal("complex-schedule", schedule.Name);
      Assert.Equal(ExportType.Incremental, schedule.Type);
      Assert.Equal(TimeSpan.FromMinutes(30), schedule.Interval);
      Assert.Equal(TimeSpan.FromMinutes(10), schedule.LookbackWindow);
      Assert.Equal(TimeSpan.FromMinutes(5), schedule.InitialDelay);
      Assert.Equal(TimeSpan.FromHours(24), schedule.InitialLookback);
      Assert.True(schedule.IncludeEventStreams);
      Assert.False(schedule.IncludeAggregates);
      Assert.True(schedule.IncludeTimeSeries);
    }
    
    [Fact]
    public void Build_WithInvalidConfiguration_ThrowsException()
    {
      var builder = new ScheduleBuilder("test");
      
      // No schedule configuration
      Assert.Throws<InvalidOperationException>(() => builder.Build());
    }
  }
}