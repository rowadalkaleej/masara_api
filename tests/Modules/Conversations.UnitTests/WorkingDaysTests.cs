using Conversations.Domain.BranchInbox;

namespace Conversations.UnitTests;

/// <summary>January 2027 in a branch in Riyadh with school from Sunday to Thursday: the 10th is a Sunday, the 14th a
/// Thursday, the 15th and 16th the weekend.</summary>
public class WorkingDaysTests
{
    private static readonly TimeZoneInfo Riyadh = TimeZoneInfo.FindSystemTimeZoneById("Asia/Riyadh");

    [Theory]
    [InlineData(10, "10:00", 12, "09:59", 1)]
    [InlineData(10, "10:00", 12, "10:00", 2)]
    [InlineData(10, "10:00", 14, "11:00", 4)]
    public void AWorkingDayHasPassed_WhenItIsTheSameTimeAgain(int fromDay, string from, int toDay, string to, int expected) =>
        Assert.Equal(expected, Between(At(fromDay, from), At(toDay, to)));

    [Fact]
    public void AWeekendInBetween_IsNotCounted()
    {
        Assert.Equal(1, Between(At(13, "10:00"), At(16, "23:59")));
        Assert.Equal(1, Between(At(13, "10:00"), At(17, "09:59")));
        Assert.Equal(2, Between(At(13, "10:00"), At(17, "10:00")));
    }

    [Fact]
    public void ADayOffInBetween_IsNotCounted()
    {
        Assert.Equal(1, Between(At(10, "10:00"), At(12, "10:00"), daysOff: 11));
        Assert.Equal(2, Between(At(10, "10:00"), At(13, "10:00"), daysOff: 11));

        // One in the weekend changes nothing.
        Assert.Equal(2, Between(At(13, "10:00"), At(17, "10:00"), daysOff: 15));
    }

    [Fact]
    public void AStartLateOnTheLastSchoolDayOfTheWeek_GoesOnAfterTheWeekend()
    {
        Assert.Equal(0, Between(At(14, "23:00"), At(17, "22:59")));
        Assert.Equal(1, Between(At(14, "23:00"), At(17, "23:00")));
        Assert.Equal(2, Between(At(14, "23:00"), At(18, "23:00")));
    }

    [Fact]
    public void AStartOnADayThatIsNotASchoolDay_CountsFromTheStartOfTheNextOne()
    {
        Assert.Equal(0, Between(At(15, "13:00"), At(17, "23:59")));
        Assert.Equal(1, Between(At(15, "13:00"), At(18, "00:00")));
        Assert.Equal(1, Between(At(10, "13:00"), At(12, "00:00"), daysOff: 10));
    }

    [Fact]
    public void BothMomentsOnTheSameDay_IsNoWorkingDay()
    {
        Assert.Equal(0, Between(At(11, "00:00"), At(11, "23:59")));
        Assert.Equal(0, Between(At(11, "10:00"), At(11, "10:00")));
        Assert.Equal(0, Between(At(15, "08:00"), At(15, "20:00")));
    }

    [Fact]
    public void TheDate_IsTheOneOnTheClockOfTheSchool()
    {
        // Thursday 22:00 in UTC is Friday 01:00 in Riyadh: nothing of the Thursday counts.
        Assert.Equal(0, Between(At(15, "01:00"), At(17, "23:59")));
        Assert.Equal(1, Between(At(15, "01:00"), At(18, "00:00")));
    }

    private static int Between(DateTimeOffset from, DateTimeOffset to, params int[] daysOff) =>
        WorkingDays.Between(from, to, Riyadh, WorkingDates(daysOff));

    /// <summary>The dates of January that are a school day of the week and not a day off.</summary>
    private static HashSet<DateOnly> WorkingDates(int[] daysOff) =>
    [
        .. Enumerable.Range(1, 31).Except(daysOff).Select(day => new DateOnly(2027, 1, day))
            .Where(d => d.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday)),
    ];

    /// <summary>The time on the clock in Riyadh, as the moment is stored: in UTC.</summary>
    private static DateTimeOffset At(int day, string time) =>
        new DateTimeOffset(new DateOnly(2027, 1, day).ToDateTime(TimeOnly.ParseExact(time, "HH:mm")), TimeSpan.FromHours(3)).ToUniversalTime();
}
