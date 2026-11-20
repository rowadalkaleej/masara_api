using BuildingBlocks;

namespace Organization.Contracts;

/// <summary>
/// The permission codes the Organization module owns, as <c>organization.&lt;resource&gt;.&lt;action&gt;</c> strings.
/// Public so other modules and the role-administration UI can name them; registered with the host in
/// <c>OrganizationModule.Register</c> through <c>IModulePermissions</c>.
/// </summary>
public static class OrganizationPermissions
{
    public const string Module = "organization";

    public const string CompanyView = "organization.company.view";
    public const string CompanyUpdate = "organization.company.update";

    /// <summary>Activate or deactivate the company: Platform Administrators only (decision D2).</summary>
    public const string CompanyManageStatus = "organization.company.manage_status";
    public const string BranchesView = "organization.branches.view";
    public const string BranchesCreate = "organization.branches.create";
    public const string BranchesUpdate = "organization.branches.update";
    public const string BranchesManage = "organization.branches.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(CompanyView, PermissionLevel.Company),
        new(CompanyUpdate, PermissionLevel.Company),
        new(CompanyManageStatus, PermissionLevel.Platform),
        new(BranchesView, PermissionLevel.Branch),
        new(BranchesCreate, PermissionLevel.Company),
        new(BranchesUpdate, PermissionLevel.Branch),
        new(BranchesManage, PermissionLevel.Company),
    ];
}
