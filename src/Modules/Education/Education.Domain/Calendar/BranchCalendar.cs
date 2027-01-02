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

/// <summary>One stretch of days that a change of the dates added to a Day off, both ends included, and when that was.</summary>
internal sealed record AddedDays(DateOnly From, DateOnly To, DateTimeOffset Since);

/// <summary>A Day off of the whole branch, with a name in both languages: one day, or the days from start to end. A date has at most one.</summary>
internal sealed class DayOff : IAuditable
{
    public const int NameMaxLength = 200;

    private DayOff()
    {
    }

    public Guid Id { get; private set; }
    public Guid BranchId { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }

    /// <summary>Included; the start date for a single day.</summary>
    public DateOnly EndDate { get; private set; }

    /// <summary>The stretches of its days that are off since a later moment than <see cref="CreatedAt"/>.</summary>
    public IReadOnlyList<AddedDays> AddedLater { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    internal static DayOff Create(Guid branchId, string nameAr, string nameEn, DateOnly start, DateOnly end, DateTimeOffset now, Guid? by) => new()
    {
        Id = Guid.CreateVersion7(),
        BranchId = branchId,
        NameAr = nameAr.Trim(),
        NameEn = nameEn.Trim(),
        StartDate = start,
        EndDate = end,
        CreatedAt = now,
        CreatedBy = by,
    };

    internal void Rename(string nameAr, string nameEn)
    {
        NameAr = nameAr.Trim();
        NameEn = nameEn.Trim();
    }

    /// <summary>A day that was off already keeps the moment since when it is.</summary>
    internal void Move(DateOnly start, DateOnly end, DateTimeOffset now)
    {
        AddedDays[] days =
        [
            .. AddedLater.Select(d => d with { From = Max(d.From, start), To = Min(d.To, end) }),
            new(start, Min(end, StartDate.AddDays(-1)), now),
            new(Max(start, EndDate.AddDays(1)), end, now),
        ];
        AddedLater = [.. days.Where(d => d.From <= d.To).OrderBy(d => d.From)];
        StartDate = start;
        EndDate = end;

        static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
        static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
    }

    /// <summary>Since when this one of its days is off.</summary>
    internal DateTimeOffset SinceOn(DateOnly day) => AddedLater.FirstOrDefault(d => d.From <= day && day <= d.To)?.Since ?? CreatedAt;
}
