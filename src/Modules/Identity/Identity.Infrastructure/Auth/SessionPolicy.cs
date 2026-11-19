using Configuration.Contracts.Settings;
using Identity.Contracts;

namespace Identity.Infrastructure.Auth;

/// <summary>Lockout and session lifetimes in effect for one sign-in or refresh, read from Configuration
/// each time so a changed setting applies to the next attempt.</summary>
internal sealed record SessionPolicy(
    int MaxFailedAttempts,
    TimeSpan LockoutDuration,
    TimeSpan AccessTokenLifetime,
    TimeSpan IdleTimeout,
    TimeSpan AbsoluteTimeout)
{
    /// <summary>Global scope until the Organization slice (O0) provides the company id; the setting
    /// definitions already allow company overrides.</summary>
    public static async Task<SessionPolicy> ReadAsync(ISettingsReader settings, CancellationToken ct)
    {
        SettingScope scope = SettingScope.Global;
        return new SessionPolicy(
            await settings.GetEffectiveAsync<int>(IdentitySettings.LockoutMaxFailedAttempts, scope, ct),
            TimeSpan.FromMinutes(await settings.GetEffectiveAsync<int>(IdentitySettings.LockoutDurationMinutes, scope, ct)),
            TimeSpan.FromMinutes(await settings.GetEffectiveAsync<int>(IdentitySettings.AccessTokenMinutes, scope, ct)),
            TimeSpan.FromMinutes(await settings.GetEffectiveAsync<int>(IdentitySettings.IdleTimeoutMinutes, scope, ct)),
            TimeSpan.FromHours(await settings.GetEffectiveAsync<int>(IdentitySettings.AbsoluteTimeoutHours, scope, ct)));
    }
}
