using Conversations.Domain.BranchInbox;

namespace Conversations.UnitTests;

/// <summary>January 2027: the 14th is a Thursday, and the 17th the Sunday after the weekend.</summary>
public class ReminderHoursTests
{
    private static readonly TimeZoneInfo Riyadh = TimeZoneInfo.FindSystemTimeZoneById("Asia/Riyadh");
    private static readonly DateOnly[] WorkingDates = [new(2027, 1, 14), new(2027, 1, 17)];

    [Theory]
    [InlineData("00:00:00", false)]
    [InlineData("07:59:59", false)]
    [InlineData("08:00:00", true)]
    [InlineData("13:00:00", true)]
    [InlineData("19:59:59", true)]
    [InlineData("20:00:00", false)]
    [InlineData("23:59:59", false)]
    public void OnAWorkingDay_TheyAreFrom8AndBefore20(string time, bool expected) =>
        Assert.Equal(expected, ReminderHours.Include(At(14, time), Riyadh, WorkingDates));

    [Fact]
    public void OnAnyOtherDay_ThereAreNone()
    {
        Assert.False(ReminderHours.Include(At(15, "10:00:00"), Riyadh, WorkingDates));
        Assert.True(ReminderHours.Include(At(17, "10:00:00"), Riyadh, WorkingDates));
        Assert.False(ReminderHours.Include(At(17, "10:00:00"), Riyadh, []));
    }

    [Fact]
    public void TheHourAndTheDate_AreThoseOnTheClockOfTheBranch()
    {
        // 23:30 on Wednesday in UTC is 08:30 on Thursday in Tokyo, and 02:30 in Riyadh.
        DateTimeOffset moment = new(2027, 1, 13, 23, 30, 0, TimeSpan.Zero);

        Assert.True(ReminderHours.Include(moment, TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo"), WorkingDates));
        Assert.False(ReminderHours.Include(moment, Riyadh, WorkingDates));
    }

    /// <summary>The time on the clock in Riyadh, as the moment is stored: in UTC.</summary>
    private static DateTimeOffset At(int day, string time) =>
        new DateTimeOffset(new DateOnly(2027, 1, day).ToDateTime(TimeOnly.ParseExact(time, "HH:mm:ss")), TimeSpan.FromHours(3)).ToUniversalTime();
}
