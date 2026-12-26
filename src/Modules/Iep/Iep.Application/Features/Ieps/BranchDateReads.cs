using Configuration.Contracts;
using Configuration.Contracts.Settings;

namespace Iep.Application.Features.Ieps;

/// <summary>The date it is somewhere: on the clock of the school, in the time zone set for the branch. Just after midnight there,
/// UTC is still on the day before.</summary>
internal sealed class BranchDateReads(ISettingsReader settings)
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    /// <summary>A stored time zone that this host does not know gives the default of the setting.</summary>
    public async Task<TimeZoneInfo> ZoneAsync(Guid branchId, CancellationToken ct) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(
            await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, SettingScope.ForBranch(branchId), ct), out TimeZoneInfo? known)
            ? known
            : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);

    public static DateOnly DateIn(TimeZoneInfo zone, DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
}
