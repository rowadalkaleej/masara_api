namespace Education.Contracts;

/// <summary>What other modules ask about a branch's calendar when they plan a day.</summary>
public interface IBranchCalendar
{
    Task<BranchCalendarDay> GetDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default);
}

/// <summary>One date in a branch.</summary>
/// <param name="IsSchoolDay">Whether its day of the week is a school day. A Day off does not change this answer: a date can be
/// a school day of the week and a Day off.</param>
/// <param name="DayOffName">The name of the Day off on the date, or null when it is not one.</param>
/// <param name="SchoolDayMinutes">The length of the branch's school day, or null while it is not set.</param>
public sealed record BranchCalendarDay(DateOnly Date, bool IsSchoolDay, string? DayOffName, int? SchoolDayMinutes);
