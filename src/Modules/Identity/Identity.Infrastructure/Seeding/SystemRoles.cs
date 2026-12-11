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
    private const string ParentsManage = "students.parents.manage";
    private const string RelationsView = "students.relations.view";
    private const string RelationsManage = "students.relations.manage";
    private const string EnrolmentsManage = "students.enrolments.manage";
    private const string ScoresView = "students.scores.view";
    private const string ScoresEnter = "students.scores.enter";
    private const string ScoresEnterAssigned = "students.scores.enter_assigned";
    private const string ResultsApprove = "students.results.approve";
    private const string IdNumberChange = "students.id_number.change";
    private const string MyChildrenView = "students.my_children.view";

    // Diagnosis plan, implementation.md §6 (written out for the same reason).
    private const string DxDefinitionsManage = "diagnosis.definitions.manage";
    private const string DxRecordsView = "diagnosis.records.view";
    private const string DxRecordsViewAssigned = "diagnosis.records.view_assigned";
    private const string DxRecordsManage = "diagnosis.records.manage";
    private const string DxRecordsVerify = "diagnosis.records.verify";
    private const string DxRecordsSuggest = "diagnosis.records.suggest";
    private const string DxAttachmentsView = "diagnosis.attachments.view";
    private const string DxCareTeamManage = "diagnosis.care_team.manage";
    private const string DxEvaluationsView = "diagnosis.evaluations.view";
    private const string DxEvaluationsManage = "diagnosis.evaluations.manage";
    private const string DxEvaluationsFill = "diagnosis.evaluations.fill";
    private const string DxEvaluationsApprove = "diagnosis.evaluations.approve";

    private static readonly string[] EducationStaffReads = [CalendarView, StructureView, GroupsView];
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
            CalendarView, StructureView,
            GroupsView, GroupsManage, CatalogView, BranchServicesView, BranchServicesManage,
            TeachersView, TeachersManage, AssignmentsView, AssignmentsManage, AssignmentsViewAssigned,
            StudentsView, StudentsViewAssigned, StudentsManage, ParentsManage, RelationsView, RelationsManage, EnrolmentsManage,
            ScoresView, ScoresEnter, ScoresEnterAssigned, ResultsApprove, IdNumberChange,
            // §6 plus what the Teacher and Specialist roles carry, so the branch manager can still assign those roles
            // (delegation stays within the assigner's own permissions, BR014).
            DxRecordsView, DxAttachmentsView, DxEvaluationsView, DxRecordsViewAssigned, DxRecordsSuggest, DxRecordsManage, DxEvaluationsFill,
        ]),
        new(SystemRoleKeys.Teacher, "معلم", "Teacher", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads, TeachingAssignable, AssignmentsViewAssigned,
                StudentsViewAssigned, ScoresEnterAssigned, DxRecordsViewAssigned, DxRecordsSuggest, DxEvaluationsView, DxEvaluationsFill]),
        new(SystemRoleKeys.Specialist, "أخصائي", "Specialist", ScopeType.Branch,
            [OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads, StudentsView, RelationsView,
                DxRecordsViewAssigned, DxRecordsManage, DxAttachmentsView, DxEvaluationsView, DxEvaluationsFill]),
        new(SystemRoleKeys.AdministrativeStaff, "موظف إداري", "Administrative Staff", ScopeType.Branch,
            [IdentityPermissions.UsersView, OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. EducationStaffReads, TeachersView,
                StudentsView, StudentsManage, ParentsManage, RelationsView, RelationsManage, EnrolmentsManage]),

        // Teachers plan D8: plans teaching (specializations, assignments) but administers no accounts.
        new(SystemRoleKeys.AcademicCoordinator, "منسق أكاديمي", "Academic Coordinator", ScopeType.Branch,
        [
            OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, .. ProfessionalReads,
            TeachersView, TeachersManage, AssignmentsView, AssignmentsManage,
            StudentsView, RelationsView, ScoresView, ScoresEnter, ResultsApprove,
            DxRecordsView, DxEvaluationsView,
        ]),

        // Students plan: every parent is a user with this role; given and removed only by the Students module.
        new(SystemRoleKeys.Parent, "ولي أمر", "Parent", ScopeType.Platform,
            [MyChildrenView, IdentityPermissions.MyContactUpdate]),

        // Decision D8: maintains and reviews the catalog organization-wide; reads the educational structure.
        new(SystemRoleKeys.SpecialEducationSupervisor, "مشرف التربية الخاصة", "Special Education Supervisor", ScopeType.Platform,
        [
            OrganizationPermissions.BranchesView, ConfigurationPermissions.SettingsView, AuditPermissions.View,
            CatalogView, "catalog.development.manage", "catalog.measurement.manage",
            "catalog.services.manage", "catalog.definitions.review", BranchServicesView,
            CalendarView, StructureView, GroupsView,
            // Diagnosis plan E2: the supervisor runs diagnoses and evaluations in every branch; students are read
            // for the student file the Diagnosis tab sits in.
            StudentsView, DxDefinitionsManage, DxRecordsView, DxRecordsManage, DxRecordsVerify, DxAttachmentsView, DxCareTeamManage,
            DxEvaluationsView, DxEvaluationsManage, DxEvaluationsFill, DxEvaluationsApprove,
        ]),
    ];
}
