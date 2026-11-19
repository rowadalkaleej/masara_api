namespace Configuration.Contracts.Settings;

/// <summary>
/// Effective setting values after Branch → Company → Global → default resolution (BR-CFG-005).
/// Every module reads settings only through this interface.
/// </summary>
public interface ISettingsReader
{
    /// <summary>The effective value of <paramref name="key"/> at <paramref name="scope"/>. Throws for a key no
    /// provider declares: reading an undeclared setting is a programming error, not a runtime condition.</summary>
    Task<T> GetEffectiveAsync<T>(string key, SettingScope scope, CancellationToken ct = default);
}
