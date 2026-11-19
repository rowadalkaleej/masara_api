using BuildingBlocks;

namespace Organization.Contracts;

/// <summary>
/// The permission codes the Organization module owns, as <c>organization.&lt;resource&gt;.&lt;action&gt;</c> strings.
/// Public so other modules and the role-administration UI can name them; registered with the host in
/// <c>OrganizationModule.Register</c> through <c>IModulePermissions</c>. Empty until the module has features.
/// </summary>
public static class OrganizationPermissions
{
    public const string Module = "organization";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [];
}
