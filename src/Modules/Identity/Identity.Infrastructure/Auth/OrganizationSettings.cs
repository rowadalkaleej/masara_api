using System.Text.Json;
using Configuration.Contracts.Settings;

namespace Identity.Infrastructure.Auth;

/// <summary>
/// Settings at the organization's (Global) level, for the security policy (password, lockout, sessions) and the
/// default language. Sign-in and password links are anonymous, so no branch applies.
/// </summary>
internal sealed class OrganizationSettings(ISettingsReader settings)
{
    public Task<IReadOnlyDictionary<string, JsonElement>> GetManyAsync(IEnumerable<string> keys, CancellationToken ct) =>
        settings.GetManyEffectiveAsync(keys, SettingScope.Global, ct);

    public Task<T> GetAsync<T>(string key, CancellationToken ct) =>
        settings.GetEffectiveAsync<T>(key, SettingScope.Global, ct);
}
