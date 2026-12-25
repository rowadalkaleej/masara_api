using BuildingBlocks;

namespace Diagnosis.Contracts;

/// <summary>The permission codes the Diagnosis module owns. What a Supervisor does is not a permission: it is asked of
/// <c>Students.Contracts.ISpecialEducationSupervision</c>.</summary>
public static class DiagnosisPermissions
{
    public const string Module = "diagnosis";

    /// <summary>Send a referral for a student of the branch: the school's teachers and specialists, the Branch
    /// Manager and the Supervisors. Administrators do not (masara_docs issue 112).</summary>
    public const string ReferralsSend = "diagnosis.referrals.send";

    /// <summary>Add and remove the items of a diagnosis section the user may fill. No role has it at first. Administrators
    /// grant it and do not hold it, because they never fill a section.</summary>
    public const string ItemsEdit = "diagnosis.items.edit";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(ReferralsSend, PermissionLevel.Branch, IsNotForAdministrators: true),
        new(ItemsEdit, PermissionLevel.Branch, IsNotForAdministrators: true),
    ];
}