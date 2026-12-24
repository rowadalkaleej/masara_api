using SharedKernel;

namespace Education.Domain.Calendar;

/// <summary>A branch's school days and school day length. A branch without a row has the defaults: Sunday to Thursday, and
/// no length.</summary>
internal sealed class BranchCalendarSettings : IAuditable
{
    /// <summary>A school day fits in one day.</summary>
    public const int SchoolDayMaxMinutes = 24 * 60;

    public static readonly IReadOnlyList<DayOfWeek> DefaultSchoolDays =
        [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday];

    private BranchCalendarSettings()
    {
    }

    public Guid BranchId { get; private set; }

    /// <summary>Without duplicates, from Sunday.</summary>
    public DayOfWeek[] SchoolDays { get; private set; } = [];

    /// <summary>Null until a Supervisor sets it.</summary>
    public int? SchoolDayMinutes { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>; 0 before the first save.</summary>
    public uint Version { get; private set; }

    internal static BranchCalendarSettings Default(Guid branchId) => new() { BranchId = branchId, SchoolDays = [.. DefaultSchoolDays] };

    internal void SetSchoolDays(IEnumerable<DayOfWeek> days) => SchoolDays = [.. days.Distinct().Order()];

    internal void SetSchoolDayMinutes(int minutes) => SchoolDayMinutes = minutes;
}

/// <summary>A named Day off of the whole branch: one day, or the days from start to end. A date has at most one.</summary>
internal sealed class DayOff : IAuditable
{
    public const int NameMaxLength = 200;

    private DayOff()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }

    /// <summary>Included; the start date for a single day.</summary>
    public DateOnly EndDate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    internal static DayOff Create(Guid branchId, string name, DateOnly start, DateOnly end, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        Name = name.Trim(),
        StartDate = start,
        EndDate = end,
        CreatedAt = now,
        CreatedBy = by,
    };
}
