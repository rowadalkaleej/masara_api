using BuildingBlocks;

namespace Configuration.Contracts;

/// <summary>
/// The permission codes the Configuration module owns, as <c>configuration.&lt;resource&gt;.&lt;action&gt;</c> strings.
/// Public so other modules and the role-administration UI can name them; registered with the host in
/// <c>ConfigurationModule.Register</c> through <c>IModulePermissions</c>. Empty until the module has features.
/// </summary>
public static class ConfigurationPermissions
{
    public const string Module = "configuration";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [];
}
