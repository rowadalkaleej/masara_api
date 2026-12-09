using Configuration.Contracts;
using Identity.Contracts;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Organization.Contracts;

namespace Identity.Infrastructure.Seeding;

/// <summary>The seeded roles and their default permissions (BRD §4 examples, Educational Foundation requirements §4).</summary>
internal static class SystemRoles
{
    // Education and Catalog codes are written out rather than referenced: Identity must not reference Catalog
    // (specializations are never permissions, v2:BR-019), and the role catalog drops any code no module registers.
    private const string CalendarView = "education.calendar.view";
    private const string StructureView = "education.structure.view";
    private const string FacilitiesView = "education.facilities.view";
    private const string FacilitiesManage = "education.facilities.manage";
    private const string GroupsView = "education.groups.view";
    private const string GroupsManage = "education.groups.manage";
    private const string CatalogView = "catalog.view";
    private const string BranchServicesView = "catalog.branch_services.view";
    private const string BranchServicesManage = "catalog.branch_services.manage";
    private const string TeachingAssignable = "education.teaching.assignable";
    private const string TeachersView = "education.teachers.view";
    private const string TeachersManage = "education.teachers.manage";
    private const string AssignmentsView = "education.assignments.view";
    private const string AssignmentsViewAssigned = "education.assignments.view_assigned";
    private const string AssignmentsManage = "education.assignments.manage";

    private static readonly string[] EducationStaffReads = [CalendarView, StructureView, FacilitiesView, GroupsView];
    private static readonly string[] ProfessionalReads = [.. EducationStaffReads, CatalogView, BranchServicesView];

    internal sealed record Definition(string Key, string NameAr, string NameEn, ScopeType Level, IReadOnlyList<string>? Defaults);

    /// <summary><see cref="Definition.Defaults"/> null means "everything allowed at the role's level", and those
    /// roles are re-synced when the catalog grows.</summary>
    public static readonly IReadOnlyList<Definition> All =
    [
        new(SystemRoleKeys.PlatformAdministrator, "مدير المنصة", "Platform Administrator", ScopeType.Platform, null),
        new(SystemRoleKeys.OrganizationAdministrator, "مدير المدارس", "Organization Administrator", ScopeType.Platform, null),
        new(SystemRoleKeys.BranchManager, "مدير الفرع", "Branch Manager", ScopeType.Branch,
        [
            IdentityPermissions.UsersView, IdentityPermissions.UsersCreate, IdentityPermissions.UsersUpdate,
            IdentityPermissions.UsersActivate, IdentityPermissions.UsersResetPassword, IdentityPermissions.RolesView,
            IdentityPermissions.AccessAssign, IdentityPermissions.SessionsManage, IdentityPermissions.SecurityEventsView,
            OrganizationPermissions.BranchesView, OrganizationPermissions.BranchesUpdate,
            ConfigurationPermissions.SettingsView, ConfigurationPermissions.SettingsManageBranchOverrides,
            ConfigurationPermissions.HistoryView, AuditPermissions.View,
            CalendarView, StructureView, FacilitiesView, FacilitiesManage,
            GroupsView, GroupsManage, CatalogView, BranchServicesView, BranchServicesManage,
            TeachersView, TeachersManage, AssignmentsView, AssignmentsManage, AssignmentsViewAssigned,
        ]),
        new(SystemRoleKeys.Teacher, "معلم", "Teacher", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads, TeachingAssignable, AssignmentsViewAssigned]),
        new(SystemRoleKeys.Specialist, "أخصائي", "Specialist", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads]),
        new(SystemRoleKeys.AdministrativeStaff, "موظف إداري", "Administrative Staff", ScopeType.Branch,
            [IdentityPermissions.UsersView, OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. EducationStaffReads, TeachersView]),

        // Teachers plan D8: plans teaching (specializations, assignments) but administers no accounts.
        new(SystemRoleKeys.AcademicCoordinator, "منسق أكاديمي", "Academic Coordinator", ScopeType.Branch,
        [
            OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads,
            TeachersView, TeachersManage, AssignmentsView, AssignmentsManage,
        ]),

        // Decision D8: maintains and reviews the catalog organization-wide; reads the educational structure.
        new(SystemRoleKeys.SpecialEducationSupervisor, "مشرف التربية الخاصة", "Special Education Supervisor", ScopeType.Platform,
        [
            OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, AuditPermissions.View,
            CatalogView, "catalog.diagnoses.manage", "catalog.development.manage", "catalog.measurement.manage",
            "catalog.services.manage", "catalog.definitions.review", BranchServicesView,
            CalendarView, StructureView, FacilitiesView, GroupsView,
        ]),
    ];
}
