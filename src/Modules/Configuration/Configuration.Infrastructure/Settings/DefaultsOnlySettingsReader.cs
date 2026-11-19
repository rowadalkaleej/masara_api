using System.Collections.Frozen;
using System.Text.Json;
using Configuration.Contracts.Settings;

namespace Configuration.Infrastructure.Settings;

/// <summary>
/// Release-1 first slice (C0): resolves every setting to its definition's default. Stored Global, Company
/// and Branch values arrive with the Configuration module's own milestone and replace this class without
/// any change to callers.
/// </summary>
internal sealed class DefaultsOnlySettingsReader(IEnumerable<ISettingDefinitionProvider> providers) : ISettingsReader
{
    private readonly FrozenDictionary<string, SettingDefinitionSpec> definitions = BuildIndex(providers);

    public Task<T> GetEffectiveAsync<T>(string key, SettingScope scope, CancellationToken ct = default) =>
        definitions.TryGetValue(key, out SettingDefinitionSpec? definition)
            ? Task.FromResult(definition.DefaultValue.Deserialize<T>()!)
            : throw new KeyNotFoundException($"No setting definition is registered for '{key}'.");

    private static FrozenDictionary<string, SettingDefinitionSpec> BuildIndex(IEnumerable<ISettingDefinitionProvider> providers)
    {
        List<SettingDefinitionSpec> all = [.. providers.SelectMany(static p => p.GetDefinitions())];
        string[] duplicates = [.. all.GroupBy(static d => d.Key, StringComparer.Ordinal).Where(static g => g.Count() > 1).Select(static g => g.Key)];
        return duplicates.Length > 0
            ? throw new InvalidOperationException("Setting keys declared more than once: " + string.Join(", ", duplicates))
            : all.ToFrozenDictionary(static d => d.Key, StringComparer.Ordinal);
    }
}
