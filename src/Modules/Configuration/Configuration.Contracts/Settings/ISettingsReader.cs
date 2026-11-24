using System.Text.Json;

namespace Configuration.Contracts.Settings;

/// <summary>
/// Effective setting values after Branch → Company → Global → default resolution (BR-CFG-005).
/// Every module reads settings only through this interface. Scoped: resolve it per request or job.
/// </summary>
public interface ISettingsReader
{
    /// <summary>The effective value of <paramref name="key"/> at <paramref name="scope"/>. Throws for a key no
    /// provider declares: reading an undeclared setting is a programming error, not a runtime condition.</summary>
    Task<T> GetEffectiveAsync<T>(string key, SettingScope scope, CancellationToken ct = default);

    /// <summary>The effective values of several keys at one scope, in one database round trip at most. Throws
    /// for an undeclared key, like <see cref="GetEffectiveAsync{T}"/>.</summary>
    Task<IReadOnlyDictionary<string, JsonElement>> GetManyEffectiveAsync(
        IEnumerable<string> keys, SettingScope scope, CancellationToken ct = default);
}
