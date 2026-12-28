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

    // Students plan, backend.md "Permissions" (written out for the same reason).
    private const string StudentsView = "students.students.view";
    private const string StudentsViewAssigned = "students.students.view_assigned";
    private const string StudentsManage = "students.students.manage";
    private const string StudentsSuspend = "students.students.suspend";
    private const string ParentsManage = "students.parents.manage";
    private const string RelationsView = "students.relations.view";
    private const string RelationsManage = "students.relations.manage";
    private const string EnrolmentsManage = "students.enrolments.manage";
    private const string ScoresView = "students.scores.view";
    private const string ScoresEnter = "students.scores.enter";
    private const string ScoresEnterAssigned = "students.scores.enter_assigned";
    private const string ResultsApprove = "students.results.approve";
    private const string IdNumberChange = "students.id_number.change";
    private const string ErasureRequest = "students.erasure.request";
    private const string MyChildrenView = "students.my_children.view";

    // Diagnosis (masara_docs issue 70). The Branch Manager sends them too; administrators do not (issue 112).
    private const string ReferralsSend = "diagnosis.referrals.send";

    // What a branch's schedule needs: the two supervisor roles only.
    private const string BranchCalendarManage = "education.branch_calendar.manage";
    private const string RoomsManage = "iep.rooms.manage";
    private const string AbsencesManage = "iep.absences.manage";
    private const string ClassSchedulesManage = "iep.class_schedules.manage";

    // Marks who is a specialist in a branch, as TeachingAssignable marks a teacher.
    private const string SpecialistsAssignable = "iep.specialists.assignable";

    private static readonly string[] EducationStaffReads = [CalendarView, StructureView, GroupsView];
    private static readonly string[] ProfessionalReads = [.. EducationStaffReads, CatalogView, BranchServicesView];

    private static readonly string[] SupervisorDefaults =
    [
        OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, AuditPermissions.View,
        CatalogView, BranchServicesView, CalendarView, StructureView, GroupsView, StudentsView, ReferralsSend,
        BranchCalendarManage, RoomsManage, AbsencesManage, ClassSchedulesManage,
    ];

    internal sealed record Definition(string Key, string NameAr, string NameEn, ScopeType Level, IReadOnlyList<string>? Defaults);

    /// <summary><see cref="Definition.Defaults"/> null means "everything allowed at the role's level that is not withheld from administrators", and those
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
            CalendarView, StructureView,
            GroupsView, GroupsManage, CatalogView, BranchServicesView, BranchServicesManage,
            TeachersView, TeachersManage, AssignmentsView, AssignmentsManage, AssignmentsViewAssigned,
            StudentsView, StudentsViewAssigned, StudentsManage, StudentsSuspend, ParentsManage, RelationsView, RelationsManage, EnrolmentsManage,
            ScoresView, ScoresEnter, ScoresEnterAssigned, ResultsApprove, IdNumberChange, ErasureRequest, ReferralsSend,
        ]),
        new(SystemRoleKeys.Teacher, "معلم", "Teacher", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads, TeachingAssignable, AssignmentsViewAssigned,
                StudentsViewAssigned, ScoresEnterAssigned, ReferralsSend]),
        new(SystemRoleKeys.Specialist, "أخصائي", "Specialist", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads, SpecialistsAssignable, StudentsView, RelationsView,
                ReferralsSend]),
        new(SystemRoleKeys.AdministrativeStaff, "موظف إداري", "Administrative Staff", ScopeType.Branch,
            [IdentityPermissions.UsersView, OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. EducationStaffReads, TeachersView,
                StudentsView, StudentsManage, ParentsManage, RelationsView, RelationsManage, EnrolmentsManage, ErasureRequest]),

        // Teachers plan D8: plans teaching (specializations, assignments) but administers no accounts.
        new(SystemRoleKeys.AcademicCoordinator, "منسق أكاديمي", "Academic Coordinator", ScopeType.Branch,
        [
            OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads,
            TeachersView, TeachersManage, AssignmentsView, AssignmentsManage,
            StudentsView, RelationsView, ScoresView, ScoresEnter, ResultsApprove,
        ]),

        // Students plan: every parent is a user with this role; given and removed only by the Students module.
        new(SystemRoleKeys.Parent, "ولي أمر", "Parent", ScopeType.Platform,
            [MyChildrenView, IdentityPermissions.MyContactUpdate]),

        // Two supervisor roles (masara_docs issue 56): the Head Supervisor in every branch, the Supervisor in their own.
        // Only the Head Supervisor maintains and reviews the catalog (decision D8): the whole organization shares it.
        // The Head Supervisor also appoints the Supervisors, in any branch.
        new(SystemRoleKeys.HeadSpecialEducationSupervisor, "المشرف العام للتربية الخاصة", "Head Special Education Supervisor", ScopeType.Platform,
        [
            .. SupervisorDefaults, "catalog.development.manage", "catalog.measurement.manage",
            "catalog.services.manage", "catalog.special_education.manage", "catalog.definitions.review", IdentityPermissions.SupervisorsAppoint,
            ConfigurationPermissions.GuardianPortalManage,
        ]),
        new(SystemRoleKeys.SpecialEducationSupervisor, "مشرف التربية الخاصة", "Special Education Supervisor", ScopeType.Branch,
            SupervisorDefaults),
    ];
}
