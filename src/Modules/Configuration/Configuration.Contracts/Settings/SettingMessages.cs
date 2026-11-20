using System.Text.Json;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;

namespace Configuration.Contracts.Settings;

/// <summary>Where a displayed value comes from.</summary>
public enum SettingSource
{
    Default,
    Global,
    Company,
    Branch,
}

/// <summary>Why a row cannot be edited at the level being viewed.</summary>
public enum SettingReadOnlyReason
{
    /// <summary>The definition allows no value at this level.</summary>
    NotOverridable,

    /// <summary>The setting may be changed only at a higher level (BR-CFG-006).</summary>
    Restricted,

    /// <summary>The caller lacks the level's permission.</summary>
    NoPermission,
}

/// <summary>A category with at least one visible setting (BR-CFG-001).</summary>
public sealed record SettingCategoryItem(SettingCategory Category, int Count);

public sealed record ListCategoriesQuery : IQuery<IReadOnlyList<SettingCategoryItem>>;

/// <summary>Every visible setting at Global (platform administrators) or Company level.</summary>
public sealed record ListSettingsQuery(SettingLevel Level) : IQuery<IReadOnlyList<SettingRow>>;

/// <summary>Every visible setting as it applies to one branch. Scope checked: 404 outside the caller's branches.</summary>
[RequiresPermission(ConfigurationPermissions.SettingsView)]
public sealed record ListBranchSettingsQuery(Guid BranchId) : IQuery<IReadOnlyList<SettingRow>>, IBranchScoped;

/// <summary>The web shell's settings (<see cref="ConfigurationSettings.ShellKeys"/>) for the caller's active scope.</summary>
public sealed record GetEffectiveSettingsQuery : IQuery<IReadOnlyDictionary<string, JsonElement>>;

/// <summary>
/// One setting at the level being viewed (BR-CFG-005, BR-CFG-006). <paramref name="Value"/> is what applies at
/// that level and <paramref name="Source"/> where it comes from; <paramref name="InheritedValue"/> and
/// <paramref name="InheritedFrom"/> are what would apply without this level's own value.
/// <paramref name="Version"/> is the <c>If-Match</c> token of this level's own value (0 when there is none).
/// Sensitive values are never returned (<paramref name="Value"/> and <paramref name="InheritedValue"/> are null).
/// <paramref name="IgnoredOverride"/> flags a stored value at a level the definition no longer allows.
/// </summary>
public sealed record SettingRow(
    string Key,
    SettingCategory Category,
    SettingValueType ValueType,
    SettingConstraints Constraints,
    string LabelKey,
    string DescriptionKey,
    JsonElement? Value,
    SettingSource Source,
    JsonElement? InheritedValue,
    SettingSource InheritedFrom,
    bool IsOverridden,
    bool CanEdit,
    SettingReadOnlyReason? ReadOnlyReason,
    bool IsSensitive,
    bool IgnoredOverride,
    uint Version);

/// <summary>The rules a value must meet, for the editor to check before saving.</summary>
public sealed record SettingConstraints(
    decimal? Min,
    decimal? Max,
    IReadOnlyList<string>? AllowedValues,
    int? MaxLength,
    bool IsRequired);
