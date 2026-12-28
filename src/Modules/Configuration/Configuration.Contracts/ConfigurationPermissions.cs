using BuildingBlocks;

namespace Configuration.Contracts;

/// <summary>
/// The permission codes the Configuration module owns, as <c>configuration.&lt;resource&gt;.&lt;action&gt;</c> strings.
/// Public so other modules and the role-administration UI can name them; registered with the host in
/// <c>ConfigurationModule.Register</c> through <c>IModulePermissions</c>.
/// </summary>
public static class ConfigurationPermissions
{
    public const string Module = "configuration";

    public const string SettingsView = "configuration.settings.view";
    public const string SettingsManageBranchOverrides = "configuration.settings.manage_branch_overrides";
    public const string SettingsUpdateGlobal = "configuration.settings.update_global";
    public const string HistoryView = "configuration.history.view";

    /// <summary>Close the Guardian portal for every guardian, and open it again.</summary>
    public const string GuardianPortalManage = "configuration.guardian_portal.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(SettingsView, PermissionLevel.Branch),
        new(SettingsManageBranchOverrides, PermissionLevel.Branch),
        new(SettingsUpdateGlobal, PermissionLevel.Platform),
        new(HistoryView, PermissionLevel.Branch),
        new(GuardianPortalManage, PermissionLevel.Platform),
    ];
}
