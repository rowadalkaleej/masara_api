using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Students.Contracts;

namespace Diagnosis.Application.Features;

/// <summary>A date on which the Supervisors of the student are reminded of something.</summary>
/// <param name="Id">What they are reminded of.</param>
internal sealed record DueReminder(Guid Id, Guid StudentId, DateOnly On);

/// <summary>"Today" everywhere in this module: the date on the clock of the school, in the time zone set for the branch the
/// student is in now. Just after midnight there, UTC is still on the day before.</summary>
internal sealed class TodayReads(ISettingsReader settings, IStudentDirectory students, TimeProvider clock)
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    /// <summary>For a student who does not exist, the date by the setting of the whole school.</summary>
    public async Task<DateOnly> ForStudentAsync(Guid studentId, CancellationToken ct) =>
        await AtAsync((await students.GetAsync([studentId], ct)).SingleOrDefault() is { } student
            ? SettingScope.ForBranch(student.BranchId) : SettingScope.Global, clock.GetUtcNow(), ct);

    public Task<DateOnly> InBranchAsync(Guid branchId, CancellationToken ct) => InBranchAsync(branchId, clock.GetUtcNow(), ct);

    /// <summary>The date it was there at that moment.</summary>
    public Task<DateOnly> InBranchAsync(Guid branchId, DateTimeOffset moment, CancellationToken ct) => AtAsync(SettingScope.ForBranch(branchId), moment, ct);

    /// <summary>The last date that can have started anywhere: no clock is a whole day ahead of UTC. Which dates were reached
    /// says <see cref="ReachedAsync"/>.</summary>
    public DateOnly LatestAnywhere => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(1);

    /// <summary>Those whose date has started on the clock of the branch the student is in. Only of applicants and enrolled
    /// students: nobody is reminded of one who left.</summary>
    public async Task<IReadOnlyList<DueReminder>> ReachedAsync(IReadOnlyCollection<DueReminder> due, CancellationToken ct)
    {
        var branches = (await students.GetAsync(due.Select(d => d.StudentId), ct)).Where(s => s.IsApplicantOrEnrolled).ToDictionary(s => s.Id, s => s.BranchId);
        List<DueReminder> reached = [];
        foreach (IGrouping<Guid, DueReminder> inBranch in due.Where(d => branches.ContainsKey(d.StudentId)).GroupBy(d => branches[d.StudentId]))
        {
            DateOnly date = await InBranchAsync(inBranch.Key, ct);
            reached.AddRange(inBranch.Where(d => d.On <= date));
        }

        return reached;
    }

    /// <summary>A stored time zone that this host does not know gives the default of the setting.</summary>
    private async Task<DateOnly> AtAsync(SettingScope scope, DateTimeOffset moment, CancellationToken ct)
    {
        string id = await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, scope, ct);
        TimeZoneInfo zone = TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? known)
            ? known : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
    }
}
