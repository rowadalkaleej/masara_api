using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;
using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;

namespace Configuration.Infrastructure.Settings;

/// <summary>One declared setting with the module that declared it and its place in its category.</summary>
internal sealed record CatalogEntry(SettingDefinitionSpec Spec, string Module, int DisplayOrder)
{
    public bool IsRequired => Spec.DefaultValue.ValueKind != JsonValueKind.Null;

    public bool AllowsAt(SettingLevel level) => level switch
    {
        SettingLevel.Global => true,
        SettingLevel.Company => Spec.OverridableAt.HasFlag(SettingLevels.Company),
        _ => Spec.OverridableAt.HasFlag(SettingLevels.Branch),
    };

    /// <summary>BR-CFG-006: a value is edited at <paramref name="level"/> only if that level is not below
    /// <see cref="SettingDefinitionSpec.EditableFrom"/> (Global is the highest).</summary>
    public bool EditableAt(SettingLevel level) => level <= Spec.EditableFrom;

    public SettingConstraints Constraints => new(Spec.Min, Spec.Max, Spec.AllowedValues, Spec.MaxLength, IsRequired);
}

/// <summary>
/// Every setting declared by a registered <see cref="ISettingDefinitionProvider"/>: the source of truth for
/// definitions at runtime (the table is its synced copy). Built once; a duplicate key, a malformed key or a
/// default that breaks its own rules fails start-up.
/// </summary>
internal sealed partial class SettingCatalog
{
    public SettingCatalog(IEnumerable<ISettingDefinitionProvider> providers)
    {
        List<CatalogEntry> all = [];
        List<SettingRule> rules = [];
        foreach (ISettingDefinitionProvider provider in providers)
        {
            rules.AddRange(provider.GetRules());
            string module = provider.GetType().Namespace?.Split('.')[0] ?? provider.GetType().Name;
            all.AddRange(provider.GetDefinitions().Select((spec, index) => new CatalogEntry(spec, module, (index + 1) * 10)));
        }

        string[] duplicates = [.. all.GroupBy(static e => e.Spec.Key, StringComparer.Ordinal).Where(static g => g.Count() > 1).Select(static g => g.Key)];
        if (duplicates.Length > 0)
        {
            throw new InvalidOperationException("Setting keys declared more than once: " + string.Join(", ", duplicates));
        }

        foreach (CatalogEntry entry in all)
        {
            if (entry.Spec.Key.Length > SettingDefinition.KeyMaxLength || !KeyRegex().IsMatch(entry.Spec.Key))
            {
                throw new InvalidOperationException($"Setting key '{entry.Spec.Key}' is not a valid key.");
            }

            if (entry.IsRequired && SettingValueValidator.Validate(entry, entry.Spec.DefaultValue) is { } error)
            {
                throw new InvalidOperationException($"The default of '{entry.Spec.Key}' breaks its own rules ({error.Code}).");
            }
        }

        var declared = all.ToDictionary(static e => e.Spec.Key, StringComparer.Ordinal);
        foreach (SettingRule rule in rules)
        {
            if (rule.Keys.Any(k => !declared.ContainsKey(k)))
            {
                throw new InvalidOperationException($"Setting rule '{rule.Code}' names an undeclared setting.");
            }

            if (!rule.Holds(rule.Keys.ToDictionary(k => k, k => declared[k].Spec.DefaultValue, StringComparer.Ordinal)))
            {
                throw new InvalidOperationException($"The defaults break setting rule '{rule.Code}'.");
            }
        }

        rulesByKey = rules.SelectMany(r => r.Keys.Select(k => (Key: k, Rule: r)))
            .GroupBy(static x => x.Key, StringComparer.Ordinal)
            .ToFrozenDictionary(static g => g.Key, static g => (IReadOnlyList<SettingRule>)[.. g.Select(static x => x.Rule)], StringComparer.Ordinal);
        Entries = [.. all.OrderBy(static e => e.Spec.Category).ThenBy(static e => e.DisplayOrder).ThenBy(static e => e.Spec.Key, StringComparer.Ordinal)];
        byKey = Entries.ToFrozenDictionary(static e => e.Spec.Key, StringComparer.Ordinal);
    }

    private readonly FrozenDictionary<string, CatalogEntry> byKey;
    private readonly FrozenDictionary<string, IReadOnlyList<SettingRule>> rulesByKey;

    /// <summary>The rules that involve <paramref name="key"/>.</summary>
    public IReadOnlyList<SettingRule> RulesFor(string key) => rulesByKey.GetValueOrDefault(key) ?? [];

    /// <summary>Ordered by category, then declaration order.</summary>
    public IReadOnlyList<CatalogEntry> Entries { get; }

    public CatalogEntry? Find(string key) => byKey.GetValueOrDefault(key);

    public CatalogEntry Get(string key) =>
        byKey.TryGetValue(key, out CatalogEntry? entry)
            ? entry
            : throw new KeyNotFoundException($"No setting definition is registered for '{key}'.");

    [GeneratedRegex(SettingDefinition.KeyPattern)]
    private static partial Regex KeyRegex();
}
