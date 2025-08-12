using System;
using Xunit;
using Critter.Analytics.Core.Configuration;
using Critter.Analytics.Core.Models;

namespace Critter.Analytics.UnitTests.Configuration
{
  public class ExportScheduleTests
  {
    [Fact]
    public void GetNextOccurrence_WithInterval_ReturnsCorrectTime()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        Interval = TimeSpan.FromHours(1)
      };
      
      var from = new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc);
      var expected = from.Add(TimeSpan.FromHours(1));
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Fact]
    public void GetNextOccurrence_WithDailyAtFuture_ReturnsSameDay()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        DailyAt = new TimeOnly(15, 30)
      };
      
      var from = new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc);
      var expected = new DateTime(2023, 1, 1, 15, 30, 0, DateTimeKind.Utc);
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Fact]
    public void GetNextOccurrence_WithDailyAtPast_ReturnsNextDay()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        DailyAt = new TimeOnly(8, 0)
      };
      
      var from = new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc);
      var expected = new DateTime(2023, 1, 2, 8, 0, 0, DateTimeKind.Utc);
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Theory]
    [InlineData(DayOfWeek.Sunday, 1, 8)] // Sunday from Sunday (next Sunday is 8th)
    [InlineData(DayOfWeek.Monday, 1, 2)] // Monday from Sunday
    [InlineData(DayOfWeek.Tuesday, 1, 3)] // Tuesday from Sunday
    [InlineData(DayOfWeek.Saturday, 1, 7)] // Saturday from Sunday
    public void GetNextOccurrence_WithWeeklyOn_ReturnsCorrectDay(DayOfWeek targetDay, int fromDay, int expectedDay)
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        WeeklyOn = targetDay
      };
      
      var from = new DateTime(2023, 1, fromDay, 10, 0, 0, DateTimeKind.Utc); // January 1, 2023 is Sunday
      var expected = new DateTime(2023, 1, expectedDay, 0, 0, 0, DateTimeKind.Utc);
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Fact]
    public void GetNextOccurrence_WithWeeklyOnAndDailyAt_ReturnsCorrectTime()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        WeeklyOn = DayOfWeek.Wednesday,
        DailyAt = new TimeOnly(14, 30)
      };
      
      var from = new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc); // Sunday
      var expected = new DateTime(2023, 1, 4, 14, 30, 0, DateTimeKind.Utc); // Wednesday
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Theory]
    [InlineData(1, 31, 2, 1)] // 1st of month to 1st of next month
    [InlineData(15, 31, 2, 15)] // 15th of month to 15th of next month  
    [InlineData(31, 31, 2, 28)] // 31st of January to 28th of February (non-leap year)
    public void GetNextOccurrence_WithMonthlyOnDay_ReturnsCorrectDay(int targetDay, int fromDay, int expectedMonth, int expectedDay)
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        MonthlyOnDay = targetDay
      };
      
      var from = new DateTime(2023, 1, fromDay, 10, 0, 0, DateTimeKind.Utc);
      var expected = new DateTime(2023, expectedMonth, expectedDay, 0, 0, 0, DateTimeKind.Utc);
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Fact]
    public void GetNextOccurrence_WithMonthlyOnDayAndDailyAt_ReturnsCorrectTime()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        MonthlyOnDay = 15,
        DailyAt = new TimeOnly(9, 0)
      };
      
      var from = new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc);
      var expected = new DateTime(2023, 1, 15, 9, 0, 0, DateTimeKind.Utc);
      
      var actual = schedule.GetNextOccurrence(from);
      
      Assert.Equal(expected, actual);
    }
    
    [Fact]
    public void GetNextOccurrence_NoConfiguration_ThrowsException()
    {
      var schedule = new ExportSchedule
      {
        Name = "test"
      };
      
      Assert.Throws<InvalidOperationException>(() => schedule.GetNextOccurrence());
    }
    
    [Fact]
    public void Validate_ValidSchedule_DoesNotThrow()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        Interval = TimeSpan.FromHours(1),
        Type = ExportType.Incremental
      };
      
      schedule.Validate(); // Should not throw
    }
    
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void Validate_InvalidName_ThrowsException(string name)
    {
      var schedule = new ExportSchedule
      {
        Name = name,
        Interval = TimeSpan.FromHours(1)
      };
      
      Assert.Throws<ArgumentException>(() => schedule.Validate());
    }
    
    [Fact]
    public void Validate_NoScheduleConfiguration_ThrowsException()
    {
      var schedule = new ExportSchedule
      {
        Name = "test"
      };
      
      Assert.Throws<InvalidOperationException>(() => schedule.Validate());
    }
    
    [Fact]
    public void Validate_NegativeInterval_ThrowsException()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        Interval = TimeSpan.FromHours(-1)
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Validate());
    }
    
    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(-1)]
    public void Validate_InvalidMonthlyOnDay_ThrowsException(int day)
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        MonthlyOnDay = day
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Validate());
    }
    
    [Fact]
    public void Validate_NegativeLookbackWindow_ThrowsException()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        Interval = TimeSpan.FromHours(1),
        LookbackWindow = TimeSpan.FromMinutes(-1)
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Validate());
    }
    
    [Fact]
    public void Validate_NegativeInitialDelay_ThrowsException()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        Interval = TimeSpan.FromHours(1),
        InitialDelay = TimeSpan.FromMinutes(-1)
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Validate());
    }
    
    [Fact]
    public void Validate_ZeroInitialLookback_ThrowsException()
    {
      var schedule = new ExportSchedule
      {
        Name = "test",
        Interval = TimeSpan.FromHours(1),
        InitialLookback = TimeSpan.Zero
      };
      
      Assert.Throws<ArgumentOutOfRangeException>(() => schedule.Validate());
    }
  }
}