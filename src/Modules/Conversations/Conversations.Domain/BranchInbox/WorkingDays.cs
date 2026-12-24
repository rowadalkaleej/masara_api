namespace Conversations.Domain.BranchInbox;

/// <summary>Counts working days between two moments. Time passes on working dates only, from midnight to midnight on the
/// clock of the school, and a working day is 24 hours of it: from Thursday 14:00, over a weekend, the first has passed on
/// Sunday 14:00. What begins on another date begins to count at the start of the next working date.</summary>
internal static class WorkingDays
{
    /// <summary>How many whole working days have passed. <paramref name="workingDates"/> has at least those from the date of
    /// <paramref name="from"/> to the date of <paramref name="to"/>.</summary>
    public static int Between(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone, IEnumerable<DateOnly> workingDates)
    {
        DateTime start = TimeZoneInfo.ConvertTime(from, zone).DateTime;
        DateTime end = TimeZoneInfo.ConvertTime(to, zone).DateTime;
        TimeSpan passed = TimeSpan.Zero;
        foreach (DateOnly date in workingDates)
        {
            var midnight = date.ToDateTime(TimeOnly.MinValue);
            DateTime begins = start > midnight ? start : midnight;
            DateTime ends = end < midnight.AddDays(1) ? end : midnight.AddDays(1);
            if (ends > begins)
            {
                passed += ends - begins;
            }
        }

        return passed.Days;
    }
}
