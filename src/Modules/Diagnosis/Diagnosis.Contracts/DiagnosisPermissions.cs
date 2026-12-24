using BuildingBlocks;

namespace Diagnosis.Contracts;

/// <summary>The permission codes the Diagnosis module owns. What a Supervisor does is not a permission: it is asked of
/// <c>Students.Contracts.ISpecialEducationSupervision</c>.</summary>
public static class DiagnosisPermissions
{
    public const string Module = "diagnosis";

    /// <summary>Send a referral for a student of the branch: the school's teachers and specialists, and the Supervisors.</summary>
    public const string ReferralsSend = "diagnosis.referrals.send";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(ReferralsSend, PermissionLevel.Branch),
    ];
}