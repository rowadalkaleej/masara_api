using BuildingBlocks;

namespace Diagnosis.Contracts;

/// <summary>The permission codes the Diagnosis module owns: none until the new diagnosis design is built.</summary>
public static class DiagnosisPermissions
{
    public const string Module = "diagnosis";

    public static IReadOnlyList<PermissionDefinition> All { get; } = [];
}
