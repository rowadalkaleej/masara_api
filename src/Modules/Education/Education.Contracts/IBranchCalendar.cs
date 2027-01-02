namespace Education.Contracts;

/// <summary>What other modules ask about a branch's calendar when they plan a day.</summary>
public interface IBranchCalendar
{
    Task<BranchCalendarDay> GetDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default);

    /// <summary>Every date from <paramref name="from"/> to <paramref name="to"/>, both included, in order. The number of dates
    /// does not change the number of queries.</summary>
    Task<IReadOnlyList<BranchCalendarDay>> GetDaysAsync(Guid branchId, DateOnly from, DateOnly to, CancellationToken ct = default);
}

/// <summary>One date in a branch.</summary>
/// <param name="IsSchoolDay">Whether its day of the week is a school day. A Day off does not change this answer: a date can be
/// a school day of the week and a Day off.</param>
/// <param name="DayOffNameAr">The Arabic name of the Day off on the date, or null when it is not one.</param>
/// <param name="DayOffNameEn">The English one, null in the same case.</param>
/// <param name="SchoolDayMinutes">The length of the branch's school day, or null while it is not set.</param>
public sealed record BranchCalendarDay(DateOnly Date, bool IsSchoolDay, string? DayOffNameAr, string? DayOffNameEn, int? SchoolDayMinutes)
{
    /// <summary>The Day off; null when the date is not one.</summary>
    public Guid? DayOffId { get; init; }

    public bool IsDayOff => DayOffId is not null;

    /// <summary>Since when the date is off: when the Day off was added, or got this date with a later change; null when the date is not one.</summary>
    public DateTimeOffset? DayOffSince { get; init; }
}
