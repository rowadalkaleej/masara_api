namespace Conversations.Domain.BranchInbox;

/// <summary>When the Supervisors may be reminded: in the daytime of a working day, on the clock of the branch. Fixed: no
/// setting changes it.</summary>
internal static class ReminderHours
{
    /// <summary>The first moment of the day at which a reminder goes out.</summary>
    public static readonly TimeOnly Start = new(8, 0);

    /// <summary>From this moment on, none goes out any more that day.</summary>
    public static readonly TimeOnly End = new(20, 0);

    /// <summary>Whether the moment is within them. <paramref name="workingDates"/> has at least the date of the moment, if
    /// that is a working one.</summary>
    public static bool Include(DateTimeOffset moment, TimeZoneInfo zone, IEnumerable<DateOnly> workingDates)
    {
        DateTime local = TimeZoneInfo.ConvertTime(moment, zone).DateTime;
        var time = TimeOnly.FromDateTime(local);
        return time >= Start && time < End && workingDates.Contains(DateOnly.FromDateTime(local));
    }
}
