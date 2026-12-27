using Configuration.Contracts;
using Configuration.Contracts.Settings;

namespace Conversations.Application.BranchInbox;

/// <summary>The clock on the wall of a branch.</summary>
internal sealed class BranchClockReads(ISettingsReader settings, TimeProvider clock)
{
    private static readonly string DefaultTimeZone =
        new ConfigurationSettings().GetDefinitions().Single(d => d.Key == ConfigurationSettings.TimeZone).DefaultValue.GetString()!;

    /// <summary>The time zone set for the branch. One that was stored and that this host does not know gives the default of the setting: things go on,
    /// with times that may be some hours off.</summary>
    public async Task<TimeZoneInfo> ZoneAsync(Guid branchId, CancellationToken ct) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(
            await settings.GetEffectiveAsync<string>(ConfigurationSettings.TimeZone, SettingScope.ForBranch(branchId), ct), out TimeZoneInfo? zone)
                ? zone
                : TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);

    public async Task<DateOnly> TodayAsync(Guid branchId, CancellationToken ct) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), await ZoneAsync(branchId, ct)).DateTime);
}
