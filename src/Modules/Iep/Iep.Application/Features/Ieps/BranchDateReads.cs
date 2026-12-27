using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Students.Contracts;

namespace Iep.Application.Features.Ieps;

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

    /// <summary>On the clock of the branch the student is in.</summary>
    public async Task<DateOnly> TodayAsync(StudentSummary student, CancellationToken ct) => DateIn(await ZoneAsync(student.BranchId, ct), clock.GetUtcNow());

    /// <summary>By student, the date it is in their branch.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> TodayOfAsync(IEnumerable<StudentSummary> students, DateTimeOffset now, CancellationToken ct)
    {
        Dictionary<Guid, DateOnly> today = [];
        foreach (IGrouping<Guid, StudentSummary> inBranch in students.GroupBy(s => s.BranchId))
        {
            DateOnly there = DateIn(await ZoneAsync(inBranch.Key, ct), now);
            foreach (StudentSummary student in inBranch)
            {
                today.Add(student.Id, there);
            }
        }

        return today;
    }

    /// <summary>The last date that it can be anywhere: no clock is a whole day ahead of UTC.</summary>
    public static DateOnly LatestDate(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);

    /// <summary>The first date that it can be anywhere: no clock is a whole day behind UTC.</summary>
    public static DateOnly EarliestDate(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);

    public static DateOnly DateIn(TimeZoneInfo zone, DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);

    /// <param name="moment">Null when it has not come.</param>
    public static DateOnly? DateIn(TimeZoneInfo zone, DateTimeOffset? moment) => moment is { } at ? DateIn(zone, at) : null;
}
