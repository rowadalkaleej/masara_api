using System.Text.Json;
using Configuration.Contracts.Settings;
using Organization.Contracts.Directory;

namespace Identity.Infrastructure.Auth;

/// <summary>
/// Settings at the company's scope, for the security policy (password, lockout, sessions) and the default
/// language. Sign-in and password links are anonymous, so the company comes from the directory, not the
/// request scope. Scoped: the company is looked up once per request.
/// </summary>
internal sealed class CompanySettings(ISettingsReader settings, ICompanyDirectory companies)
{
    private SettingScope? scope;

    public async Task<IReadOnlyDictionary<string, JsonElement>> GetManyAsync(IEnumerable<string> keys, CancellationToken ct) =>
        await settings.GetManyEffectiveAsync(keys, await ScopeAsync(ct), ct);

    public async Task<T> GetAsync<T>(string key, CancellationToken ct) =>
        await settings.GetEffectiveAsync<T>(key, await ScopeAsync(ct), ct);

    private async Task<SettingScope> ScopeAsync(CancellationToken ct) =>
        scope ??= await companies.GetDefaultAsync(ct) is { } company ? SettingScope.ForCompany(company.Id) : SettingScope.Global;
}
