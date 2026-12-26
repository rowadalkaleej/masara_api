using BuildingBlocks.Persistence;

namespace Education.Infrastructure.Persistence;

internal static class CalendarLocks
{
    private const string Year = "education.academic_year";

    /// <summary>Changes of one year and its terms run one after the other from here on: left to the constraint alone, two
    /// overlapping terms can deadlock. Everything that the command decides on is read after this.</summary>
    public static Task LockYearAsync(this EducationDbContext db, Guid yearId, CancellationToken ct) =>
        db.Database.LockAsync(Year, yearId, ct);

    /// <summary>The year and its terms stay as they are from here on: for commands that save something in the year. They do not
    /// wait for each other, only for changes of the year. Taken before any other lock, so that no two commands wait for each
    /// other. Everything that the command decides on is read after this.</summary>
    public static Task KeepYearAsync(this EducationDbContext db, Guid yearId, CancellationToken ct) =>
        db.Database.LockSharedAsync(Year, yearId, ct);
}
