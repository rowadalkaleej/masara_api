using BuildingBlocks;

namespace Diagnosis.Contracts;

/// <summary>The permission codes the Diagnosis module owns (Diagnosis v2 step 1, backend.md §1).</summary>
public static class DiagnosisPermissions
{
    public const string Module = "diagnosis";

    /// <summary>Read the diagnosis categories and diagnoses (every staff role, P2). Branch level.</summary>
    public const string DefinitionsView = "diagnosis.definitions.view";

    /// <summary>Create, edit, move, order, activate and delete categories and diagnoses (Special Education
    /// Supervisor, P1, O1, O5). Platform level: the list is organisation-wide.</summary>
    public const string DefinitionsManage = "diagnosis.definitions.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(DefinitionsView, PermissionLevel.Branch),
        new(DefinitionsManage, PermissionLevel.Platform),
    ];
}
