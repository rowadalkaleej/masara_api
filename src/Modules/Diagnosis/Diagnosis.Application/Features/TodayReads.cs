using Configuration.Contracts;
using Configuration.Contracts.Settings;
using Students.Contracts;

namespace Diagnosis.Application.Features;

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

    /// <summary>A stored time zone that this host does not know gives the default of the setting.</summary>
    private async Task<DateOnly> AtAsync(SettingScope scope, DateTimeOffset moment, CancellationToken ct)
    {
        string id = await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, scope, ct);
        TimeZoneInfo zone = TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? known)
            ? known : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
    }
}
