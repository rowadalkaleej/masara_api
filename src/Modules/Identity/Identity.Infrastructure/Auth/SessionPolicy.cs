using System.Text.Json;
using Identity.Contracts;

namespace Identity.Infrastructure.Auth;

/// <summary>Lockout and session lifetimes in effect for one sign-in or refresh, read from Configuration at the
/// global scope each time (one cached read), so a changed setting applies to the next attempt.</summary>
internal sealed record SessionPolicy(
    int MaxFailedAttempts,
    TimeSpan LockoutDuration,
    TimeSpan AccessTokenLifetime,
    TimeSpan IdleTimeout,
    TimeSpan AbsoluteTimeout)
{
    private static readonly string[] Keys =
    [
        IdentitySettings.LockoutMaxFailedAttempts, IdentitySettings.LockoutDurationMinutes, IdentitySettings.AccessTokenMinutes,
        IdentitySettings.IdleTimeoutMinutes, IdentitySettings.AbsoluteTimeoutHours,
    ];

    public static async Task<SessionPolicy> ReadAsync(OrganizationSettings settings, CancellationToken ct)
    {
        IReadOnlyDictionary<string, JsonElement> v = await settings.GetManyAsync(Keys, ct);
        return new SessionPolicy(
            v[IdentitySettings.LockoutMaxFailedAttempts].GetInt32(),
            TimeSpan.FromMinutes(v[IdentitySettings.LockoutDurationMinutes].GetInt32()),
            TimeSpan.FromMinutes(v[IdentitySettings.AccessTokenMinutes].GetInt32()),
            TimeSpan.FromMinutes(v[IdentitySettings.IdleTimeoutMinutes].GetInt32()),
            TimeSpan.FromHours(v[IdentitySettings.AbsoluteTimeoutHours].GetInt32()));
    }
}
