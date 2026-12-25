using BuildingBlocks;

namespace Catalog.Contracts;

/// <summary>The permission codes the Catalog module owns (requirements §4). Specializations are never permissions
/// (v2:BR-019): nothing here or in Identity reads them.</summary>
public static class CatalogPermissions
{
    public const string Module = "catalog";

    public const string View = "catalog.view";
    public const string DevelopmentManage = "catalog.development.manage";
    public const string MeasurementManage = "catalog.measurement.manage";
    public const string ServicesManage = "catalog.services.manage";

    /// <summary>Maintains every kind of the special education catalog, from the medical categories to the checklists, and what
    /// goes with them: the standard set, the links and the decisions on own text (masara_docs issue 48). It also deletes an
    /// unused entry of the older lists. Only the Head Supervisor holds it (masara_docs issue 112): administrators read the
    /// catalog.</summary>
    public const string SpecialEducationManage = "catalog.special_education.manage";

    public const string DefinitionsReview = "catalog.definitions.review";
    public const string BranchServicesView = "catalog.branch_services.view";
    public const string BranchServicesManage = "catalog.branch_services.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(View, PermissionLevel.Branch),
        new(DevelopmentManage, PermissionLevel.Platform),
        new(MeasurementManage, PermissionLevel.Platform),
        new(ServicesManage, PermissionLevel.Platform),
        new(SpecialEducationManage, PermissionLevel.Platform, IsSupervisorOnly: true),
        new(DefinitionsReview, PermissionLevel.Platform),
        new(BranchServicesView, PermissionLevel.Branch),
        new(BranchServicesManage, PermissionLevel.Branch),
    ];
}
