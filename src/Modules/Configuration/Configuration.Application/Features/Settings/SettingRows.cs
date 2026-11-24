using System.Text.Json;
using Configuration.Contracts.Settings;
using Configuration.Infrastructure.Persistence;
using Configuration.Infrastructure.Settings;

namespace Configuration.Application.Features.Settings;

/// <summary>Who may edit at the level being viewed: the level's permission, held in the right scope.</summary>
internal readonly record struct EditRights(bool HasPermission);

/// <summary>
/// Builds the rows of one settings screen: every visible definition with its value at the viewed level, where it
/// comes from, what it would inherit, and whether the caller may edit it there. One query whatever the number
/// of definitions: the stored values (with versions) at Global, the company and the branch.
/// </summary>
internal static class SettingRows
{
    public static async Task<IReadOnlyList<SettingRow>> BuildAsync(
        ConfigurationDbContext db, SettingCatalog catalog, SettingLevel viewed, Guid? companyId, Guid? branchId, EditRights rights, CancellationToken ct, string? onlyKey = null)
    {
        IReadOnlyCollection<string>? keys = onlyKey is null ? null : [onlyKey];
        Dictionary<string, StoredValues> stored = await StoredValuesQuery.LoadAsync(db, keys, companyId, branchId, ct);

        return [.. catalog.Entries
            .Where(e => onlyKey is null || e.Spec.Key == onlyKey)
            .Select(e => ToRow(e, viewed, stored.GetValueOrDefault(e.Spec.Key), rights))];
    }

    private static SettingRow ToRow(
        CatalogEntry entry, SettingLevel viewed, StoredValues stored, EditRights rights)
    {
        SettingDefinitionSpec spec = entry.Spec;
        Resolution r = SettingResolver.Resolve(entry, viewed, stored);
        SettingReadOnlyReason? reason =
            !entry.AllowsAt(viewed) ? SettingReadOnlyReason.NotOverridable
            : !entry.EditableAt(viewed) ? SettingReadOnlyReason.Restricted
            : !rights.HasPermission ? SettingReadOnlyReason.NoPermission
            : null;
        bool overridden = entry.AllowsAt(viewed) && stored.At(viewed) is not null;

        return new SettingRow(
            spec.Key,
            spec.Category,
            spec.ValueType,
            entry.Constraints,
            spec.LabelKey + ".label",
            spec.LabelKey + ".description",
            Visible(spec, r.Value),
            r.Source,
            Visible(spec, r.Inherited),
            r.InheritedFrom,
            overridden,
            reason is null,
            reason,
            spec.IsSensitive,
            r.IgnoredOverride,
            overridden ? stored.VersionAt(viewed) : 0);
    }

    /// <summary>A sensitive value never leaves the server (decision D5).</summary>
    private static JsonElement? Visible(SettingDefinitionSpec spec, JsonElement value) => spec.IsSensitive ? null : value;
}
