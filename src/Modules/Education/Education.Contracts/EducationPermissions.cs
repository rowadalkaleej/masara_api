using BuildingBlocks;

namespace Education.Contracts;

/// <summary>The permission codes the Education module owns (requirements §4).</summary>
public static class EducationPermissions
{
    public const string Module = "education";

    public const string CalendarView = "education.calendar.view";
    public const string CalendarManage = "education.calendar.manage";
    public const string CalendarManageBranch = "education.calendar.manage_branch";
    public const string StructureView = "education.structure.view";
    public const string StructureManage = "education.structure.manage";
    public const string OfferingsView = "education.offerings.view";
    public const string OfferingsManage = "education.offerings.manage";
    public const string FacilitiesView = "education.facilities.view";
    public const string FacilitiesManage = "education.facilities.manage";
    public const string GroupsView = "education.groups.view";
    public const string GroupsManage = "education.groups.manage";

    /// <summary>A capability, not an action: the holder is a teacher in the branch where a role carrying it is
    /// assigned, so they can be given subjects, grades and teaching assignments there. Company and platform roles
    /// do not make anyone a teacher (teachers plan).</summary>
    public const string TeachingAssignable = "education.teaching.assignable";
    public const string TeachersView = "education.teachers.view";
    public const string TeachersManage = "education.teachers.manage";
    public const string AssignmentsView = "education.assignments.view";
    public const string AssignmentsViewAssigned = "education.assignments.view_assigned";
    public const string AssignmentsManage = "education.assignments.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(CalendarView, PermissionLevel.Branch),
        new(CalendarManage, PermissionLevel.Company),
        new(CalendarManageBranch, PermissionLevel.Branch),
        new(StructureView, PermissionLevel.Branch),
        new(StructureManage, PermissionLevel.Company),
        new(OfferingsView, PermissionLevel.Branch),
        new(OfferingsManage, PermissionLevel.Branch),
        new(FacilitiesView, PermissionLevel.Branch),
        new(FacilitiesManage, PermissionLevel.Branch),
        new(GroupsView, PermissionLevel.Branch),
        new(GroupsManage, PermissionLevel.Branch),
        new(TeachingAssignable, PermissionLevel.Branch, IsMarker: true),
        new(TeachersView, PermissionLevel.Branch),
        new(TeachersManage, PermissionLevel.Branch),
        new(AssignmentsView, PermissionLevel.Branch),
        new(AssignmentsViewAssigned, PermissionLevel.Branch),
        new(AssignmentsManage, PermissionLevel.Branch),
    ];
}
