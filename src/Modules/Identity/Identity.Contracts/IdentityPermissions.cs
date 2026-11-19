using BuildingBlocks;

namespace Identity.Contracts;

/// <summary>
/// The permission codes the Identity module owns, as <c>identity.&lt;resource&gt;.&lt;action&gt;</c> strings.
/// Public so other modules and the role-administration UI can name them; registered with the host in
/// <c>IdentityModule.Register</c> through <c>IModulePermissions</c>. Empty until the module has features.
/// </summary>
public static class IdentityPermissions
{
    public const string Module = "identity";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [];
}
