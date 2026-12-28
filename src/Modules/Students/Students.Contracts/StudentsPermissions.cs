using BuildingBlocks;

namespace Students.Contracts;

/// <summary>The permission codes the Students module owns (students plan, backend.md "Permissions").</summary>
public static class StudentsPermissions
{
    public const string Module = "students";

    public const string StudentsView = "students.students.view";

    /// <summary>Only the students of the groups the holder teaches this term (S16).</summary>
    public const string StudentsViewAssigned = "students.students.view_assigned";

    public const string StudentsManage = "students.students.manage";

    /// <summary>Suspend a student and lift it.</summary>
    public const string StudentsSuspend = "students.students.suspend";

    public const string ParentsManage = "students.parents.manage";
    public const string RelationsView = "students.relations.view";
    public const string RelationsManage = "students.relations.manage";
    public const string EnrolmentsManage = "students.enrolments.manage";

    /// <summary>Move a student to another branch; Platform level.</summary>
    public const string Transfer = "students.transfer";

    public const string ScoresView = "students.scores.view";
    public const string ScoresEnter = "students.scores.enter";
    public const string ScoresEnterAssigned = "students.scores.enter_assigned";
    public const string ResultsApprove = "students.results.approve";
    public const string IdNumberChange = "students.id_number.change";

    /// <summary>Record a request for the erasure of a student of the branch.</summary>
    public const string ErasureRequest = "students.erasure.request";

    /// <summary>Decide such a request, set and lift a hold, and erase at the end of a period; Platform level, for the Organization
    /// Administrator alone.</summary>
    public const string ErasureDecide = "students.erasure.decide";

    /// <summary>The Parent role: own children only; Platform level.</summary>
    public const string MyChildrenView = "students.my_children.view";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(StudentsView, PermissionLevel.Branch),
        new(StudentsViewAssigned, PermissionLevel.Branch),
        new(StudentsManage, PermissionLevel.Branch),
        new(StudentsSuspend, PermissionLevel.Branch),
        new(ParentsManage, PermissionLevel.Branch),
        new(RelationsView, PermissionLevel.Branch),
        new(RelationsManage, PermissionLevel.Branch),
        new(EnrolmentsManage, PermissionLevel.Branch),
        new(Transfer, PermissionLevel.Platform),
        new(ScoresView, PermissionLevel.Branch),
        new(ScoresEnter, PermissionLevel.Branch),
        new(ScoresEnterAssigned, PermissionLevel.Branch),
        new(ResultsApprove, PermissionLevel.Branch),
        new(IdNumberChange, PermissionLevel.Branch),
        new(ErasureRequest, PermissionLevel.Branch),
        new(ErasureDecide, PermissionLevel.Platform, IsOrganizationAdministratorOnly: true),
        new(MyChildrenView, PermissionLevel.Platform),
    ];
}
