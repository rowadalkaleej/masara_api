using System.Text.Json;
using Configuration.Contracts.Settings;

namespace Configuration.Infrastructure.Settings;

/// <summary>The stored values of one setting at the three levels that matter for one scope, with each row's
/// version (0 when there is no row).</summary>
internal readonly record struct StoredValues(
    JsonElement? Global, JsonElement? Company, JsonElement? Branch, uint GlobalVersion = 0, uint CompanyVersion = 0, uint BranchVersion = 0)
{
    public uint VersionAt(SettingLevel level) => level switch
    {
        SettingLevel.Global => GlobalVersion,
        SettingLevel.Company => CompanyVersion,
        _ => BranchVersion,
    };

    public JsonElement? At(SettingLevel level) => level switch
    {
        SettingLevel.Global => Global,
        SettingLevel.Company => Company,
        _ => Branch,
    };
}

/// <summary><paramref name="Value"/> applies at the viewed level; <paramref name="Inherited"/> would apply without the
/// viewed level's own value. <paramref name="IgnoredOverride"/>: a value is stored at a level the definition no
/// longer allows, so it is skipped.</summary>
internal readonly record struct Resolution(
    JsonElement Value,
    SettingSource Source,
    JsonElement Inherited,
    SettingSource InheritedFrom,
    bool IgnoredOverride);

/// <summary>
/// BR-CFG-005, a pure function: Branch → Company → Global → default. A value at a level the definition does not
/// allow (the definition changed after it was stored) is ignored, never applied.
/// </summary>
internal static class SettingResolver
{
    public static Resolution Resolve(CatalogEntry entry, SettingLevel viewed, StoredValues stored)
    {
        JsonElement value = entry.Spec.DefaultValue;
        SettingSource source = SettingSource.Default;
        JsonElement inherited = value;
        SettingSource inheritedFrom = source;
        bool ignored = false;

        foreach (SettingLevel level in (ReadOnlySpan<SettingLevel>)[SettingLevel.Global, SettingLevel.Company, SettingLevel.Branch])
        {
            if (level > viewed || stored.At(level) is not { } candidate)
            {
                continue;
            }

            if (!entry.AllowsAt(level))
            {
                ignored = true;
                continue;
            }

            if (level < viewed)
            {
                inherited = candidate;
                inheritedFrom = SourceOf(level);
            }

            value = candidate;
            source = SourceOf(level);
        }

        return new Resolution(value, source, inherited, inheritedFrom, ignored);
    }

    public static SettingSource SourceOf(SettingLevel level) => level switch
    {
        SettingLevel.Global => SettingSource.Global,
        SettingLevel.Company => SettingSource.Company,
        _ => SettingSource.Branch,
    };
}
