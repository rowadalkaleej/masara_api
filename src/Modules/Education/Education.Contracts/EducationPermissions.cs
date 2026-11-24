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
    ];
}
