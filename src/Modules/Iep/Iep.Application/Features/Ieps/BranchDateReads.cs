using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

/// <summary>The clock of a branch.</summary>
/// <param name="Today">The date it is there now.</param>
internal sealed record BranchClock(TimeZoneInfo Zone, DateOnly Today)
{
    /// <param name="moment">Null when it has not come.</param>
    public DateOnly? DateOf(DateTimeOffset? moment) => BranchDateReads.DateIn(Zone, moment);
}

/// <summary>The date it is somewhere: on the clock of the school, in the time zone set for the branch. Just after midnight there,
/// UTC is still on the day before.</summary>
internal sealed class BranchDateReads(ISettingsReader settings, TimeProvider clock)
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    /// <summary>A stored time zone that this host does not know gives the default of the setting.</summary>
    public async Task<TimeZoneInfo> ZoneAsync(Guid branchId, CancellationToken ct) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(
            await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, SettingScope.ForBranch(branchId), ct), out TimeZoneInfo? known)
            ? known
            : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);

    /// <summary>On the clock of this branch.</summary>
    public async Task<DateOnly> TodayInAsync(Guid branchId, CancellationToken ct) => DateIn(await ZoneAsync(branchId, ct), clock.GetUtcNow());

    /// <summary>On the clock of the branch the student is in.</summary>
    public async Task<DateOnly> TodayAsync(StudentSummary student, CancellationToken ct) => (await ClockAsync(student, ct)).Today;

    /// <summary>That of the branch the student is in.</summary>
    public async Task<BranchClock> ClockAsync(StudentSummary student, CancellationToken ct) => (await ClocksOfAsync([student], clock.GetUtcNow(), ct))[student.Id];

    /// <summary>By student, the date it is in their branch.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> TodayOfAsync(IEnumerable<StudentSummary> students, DateTimeOffset now, CancellationToken ct) =>
        (await ClocksOfAsync(students, now, ct)).ToDictionary(c => c.Key, c => c.Value.Today);

    /// <summary>By student, the clock of their branch.</summary>
    public async Task<IReadOnlyDictionary<Guid, BranchClock>> ClocksOfAsync(IEnumerable<StudentSummary> students, DateTimeOffset now, CancellationToken ct)
    {
        Dictionary<Guid, BranchClock> clocks = [];
        foreach (IGrouping<Guid, StudentSummary> inBranch in students.GroupBy(s => s.BranchId))
        {
            TimeZoneInfo zone = await ZoneAsync(inBranch.Key, ct);
            BranchClock there = new(zone, DateIn(zone, now));
            foreach (StudentSummary student in inBranch)
            {
                clocks.Add(student.Id, there);
            }
        }

        return clocks;
    }

    /// <summary>The last date that it can be anywhere: no clock is a whole day ahead of UTC.</summary>
    public static DateOnly LatestDate(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);

    /// <summary>The first date that it can be anywhere: no clock is a whole day behind UTC.</summary>
    public static DateOnly EarliestDate(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);

    public static DateOnly DateIn(TimeZoneInfo zone, DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);

    /// <param name="moment">Null when it has not come.</param>
    public static DateOnly? DateIn(TimeZoneInfo zone, DateTimeOffset? moment) => moment is { } at ? DateIn(zone, at) : null;
}
