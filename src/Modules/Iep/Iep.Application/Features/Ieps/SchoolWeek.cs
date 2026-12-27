using Education.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>The week of a branch, by the days of the week on which it has school.</summary>
/// <param name="FirstDay">The first school day after the longest break.</param>
/// <param name="LastDay">How many days after it the last school day is.</param>
internal sealed record SchoolWeek(DayOfWeek FirstDay, int LastDay)
{
    private const int Days = 7;

    /// <param name="days">At least seven in a row, with a school day among them.</param>
    public static SchoolWeek Of(IEnumerable<BranchCalendarDay> days) =>
        Of(days.Take(Days).Where(d => d.IsSchoolDay).Select(d => d.Date.DayOfWeek).ToHashSet());

    /// <summary>The first day of the first week that still has a school day on or after this day: a weekend belongs to the week that comes.</summary>
    public DateOnly FirstFrom(DateOnly day)
    {
        DateOnly start = day.AddDays(-((day.DayOfWeek - FirstDay + Days) % Days));
        return start.AddDays(LastDay) < day ? start.AddDays(Days) : start;
    }

    /// <summary>The last school day of the week that begins on this one.</summary>
    public DateOnly LastOf(DateOnly first) => first.AddDays(LastDay);

    /// <summary>The first of the seven days that belong to that week: the break before it does.</summary>
    public DateOnly StartOfBreakBefore(DateOnly first) => first.AddDays(LastDay - Days + 1);

    /// <param name="schoolDays">At least one.</param>
    private static SchoolWeek Of(HashSet<DayOfWeek> schoolDays)
    {
        // With school on every day the week begins on Sunday, and so does the choice between two breaks of the same length.
        DayOfWeek first = Enumerable.Range(0, Days).Select(d => (DayOfWeek)d).Where(schoolDays.Contains).MaxBy(LengthOfBreakBefore);
        return new SchoolWeek(first, Enumerable.Range(0, Days).Last(d => schoolDays.Contains(DayAfter(first, d))));

        int LengthOfBreakBefore(DayOfWeek day) => Enumerable.Range(1, Days - 1).TakeWhile(d => !schoolDays.Contains(DayAfter(day, Days - d))).Count();
    }

    private static DayOfWeek DayAfter(DayOfWeek day, int days) => (DayOfWeek)(((int)day + days) % Days);
}

/// <summary>One week of a branch.</summary>
/// <param name="From">The first of the seven days that belong to it: those of the break before it do.</param>
/// <param name="First">The first school day.</param>
/// <param name="Last">The last school day.</param>
/// <param name="Days">The seven days, with what the calendar says of each.</param>
internal sealed record BranchWeek(Guid BranchId, SchoolWeek Shape, DateOnly From, DateOnly First, DateOnly Last, IReadOnlyList<BranchCalendarDay> Days)
{
    public bool Has(DateOnly day) => day >= From && day <= Last;

    /// <param name="today">In the branch.</param>
    public bool IsOver(DateOnly today) => Last < today;
}

internal sealed class BranchWeekReads(IBranchCalendar calendar)
{
    /// <summary>The week that this day belongs to.</summary>
    public async Task<BranchWeek> OfAsync(Guid branchId, DateOnly day, CancellationToken ct)
    {
        IReadOnlyList<BranchCalendarDay> around = await calendar.GetDaysAsync(branchId, day.AddDays(-6), day.AddDays(6), ct);
        var shape = SchoolWeek.Of(around);
        DateOnly first = shape.FirstFrom(day);
        (DateOnly from, DateOnly last) = (shape.StartOfBreakBefore(first), shape.LastOf(first));
        return new BranchWeek(branchId, shape, from, first, last, [.. around.Where(d => d.Date >= from && d.Date <= last)]);
    }
}
