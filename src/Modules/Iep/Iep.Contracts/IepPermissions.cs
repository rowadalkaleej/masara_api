using BuildingBlocks;

namespace Iep.Contracts;

/// <summary>The permission codes the Iep module owns: the special education supervisors only.</summary>
public static class IepPermissions
{
    public const string Module = "iep";

    public const string RoomsManage = "iep.rooms.manage";
    public const string AbsencesManage = "iep.absences.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(RoomsManage, PermissionLevel.Branch, IsSupervisorOnly: true),
        new(AbsencesManage, PermissionLevel.Branch, IsSupervisorOnly: true),
    ];
}
