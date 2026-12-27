using BuildingBlocks;

namespace Iep.Contracts;

/// <summary>The permission codes the Iep module owns: what the special education supervisors alone do, and the mark
/// of a specialist.</summary>
public static class IepPermissions
{
    public const string Module = "iep";

    public const string RoomsManage = "iep.rooms.manage";
    public const string AbsencesManage = "iep.absences.manage";

    /// <summary>Everything about the Class Schedule of a branch, reading it included: a draft is for the supervisors alone.</summary>
    public const string ClassSchedulesManage = "iep.class_schedules.manage";

    /// <summary>A capability, not an action: the holder is a specialist in the branch where a role carrying it is
    /// assigned, so they can be marked absent there. Platform roles do not make anyone a specialist.</summary>
    public const string SpecialistsAssignable = "iep.specialists.assignable";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(RoomsManage, PermissionLevel.Branch, IsSupervisorOnly: true),
        new(AbsencesManage, PermissionLevel.Branch, IsSupervisorOnly: true),
        new(ClassSchedulesManage, PermissionLevel.Branch, IsSupervisorOnly: true),
        new(SpecialistsAssignable, PermissionLevel.Branch, IsMarker: true),
    ];
}
