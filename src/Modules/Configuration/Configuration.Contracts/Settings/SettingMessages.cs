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

/// <summary>Sets <paramref name="Key"/> at Global (<c>update_global</c>) or for the caller's company
/// (<c>update_company</c>). <paramref name="ExpectedVersion"/> is the row's <c>If-Match</c> (0 when it had no value).</summary>
public sealed record SetSettingCommand(string Key, SettingLevel Level, JsonElement Value, uint? ExpectedVersion) : ICommand<SettingRow>;

/// <summary>Removes the company override of <paramref name="Key"/>, restoring inheritance. Removing a missing
/// override changes nothing.</summary>
public sealed record RemoveSettingCommand(string Key, SettingLevel Level) : ICommand<SettingRow>;

/// <summary>Sets a branch override (<c>manage_branch_overrides</c> in that branch; 404 outside the caller's scope).</summary>
[RequiresPermission(ConfigurationPermissions.SettingsManageBranchOverrides)]
public sealed record SetBranchSettingCommand(string Key, Guid BranchId, JsonElement Value, uint? ExpectedVersion)
    : ICommand<SettingRow>, IBranchScoped;

/// <summary>Removes a branch override, restoring inheritance.</summary>
[RequiresPermission(ConfigurationPermissions.SettingsManageBranchOverrides)]
public sealed record RemoveBranchSettingCommand(string Key, Guid BranchId) : ICommand<SettingRow>, IBranchScoped;

/// <summary>The settings anonymous pages need (the sign-in page's language, decision D1).</summary>
public sealed record GetPublicSettingsQuery : IQuery<IReadOnlyDictionary<string, JsonElement>>;

public enum SettingChangeKind
{
    GlobalUpdated,
    OverrideSet,
    OverrideUpdated,
    OverrideRemoved,
}

/// <summary>
/// Settings History (BR-CFG-008, BR-012), newest first. Holders of <c>configuration.history.view</c> company-wide
/// see every row; branch holders see Global and Company rows and those of the branches where they hold it.
/// <paramref name="BranchId"/> filters branch rows (it is a filter, not a scope: rows outside the caller's
/// branches are never returned).
/// </summary>
public sealed record ListSettingHistoryQuery(
    string? Key,
    SettingCategory? Category,
    SettingLevel? Level,
    Guid? BranchId,
    Guid? UserId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Page = 1,
    int PageSize = 50) : IQuery<BuildingBlocks.Pagination.PageResponse<SettingChangeItem>>;

/// <summary>One change. <paramref name="OldValue"/> and <paramref name="NewValue"/> are the edited level's own values
/// (null for none, and always null when <paramref name="Masked"/>). The branch fields are set for branch rows.</summary>
public sealed record SettingChangeItem(
    Guid Id,
    string Key,
    string LabelKey,
    SettingCategory? Category,
    SettingLevel Level,
    Guid? ScopeId,
    string? BranchCode,
    string? BranchNameAr,
    string? BranchNameEn,
    SettingChangeKind ChangeType,
    JsonElement? OldValue,
    JsonElement? NewValue,
    bool Masked,
    Guid? ChangedBy,
    string? ChangedByName,
    string? ChangedByEmail,
    DateTimeOffset ChangedAt);
