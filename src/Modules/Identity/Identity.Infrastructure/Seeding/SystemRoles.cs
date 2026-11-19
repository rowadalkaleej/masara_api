using Configuration.Contracts;
using Identity.Contracts;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Organization.Contracts;

namespace Identity.Infrastructure.Seeding;

/// <summary>The six seeded roles and their default permissions (BRD §4 examples).</summary>
internal static class SystemRoles
{
    internal sealed record Definition(string Key, string NameAr, string NameEn, ScopeType Level, IReadOnlyList<string>? Defaults);

    /// <summary><see cref="Definition.Defaults"/> null means "everything allowed at the role's level", and those
    /// roles are re-synced when the catalog grows.</summary>
    public static readonly IReadOnlyList<Definition> All =
    [
        new(SystemRoleKeys.PlatformAdministrator, "مدير المنصة", "Platform Administrator", ScopeType.Platform, null),
        new(SystemRoleKeys.CompanyAdministrator, "مدير المدارس", "Company Administrator", ScopeType.Company, null),
        new(SystemRoleKeys.BranchManager, "مدير الفرع", "Branch Manager", ScopeType.Branch,
        [
            IdentityPermissions.UsersView, IdentityPermissions.UsersCreate, IdentityPermissions.UsersUpdate,
            IdentityPermissions.UsersActivate, IdentityPermissions.UsersResetPassword, IdentityPermissions.RolesView,
            IdentityPermissions.AccessAssign, IdentityPermissions.SessionsManage, IdentityPermissions.SecurityEventsView,
            OrganizationPermissions.BranchesView, OrganizationPermissions.BranchesUpdate,
            ConfigurationPermissions.SettingsView, ConfigurationPermissions.SettingsManageBranchOverrides,
            ConfigurationPermissions.HistoryView, AuditPermissions.View,
        ]),
        new(SystemRoleKeys.Teacher, "معلم", "Teacher", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView]),
        new(SystemRoleKeys.Specialist, "أخصائي", "Specialist", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView]),
        new(SystemRoleKeys.AdministrativeStaff, "موظف إداري", "Administrative Staff", ScopeType.Branch,
            [IdentityPermissions.UsersView, OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView]),
    ];
}
