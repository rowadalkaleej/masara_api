using BuildingBlocks;

namespace Catalog.Contracts;

/// <summary>The permission codes the Catalog module owns (requirements §4). Specializations are never permissions
/// (v2:BR-019): nothing here or in Identity reads them.</summary>
public static class CatalogPermissions
{
    public const string Module = "catalog";

    public const string View = "catalog.view";
    public const string DiagnosesManage = "catalog.diagnoses.manage";
    public const string DevelopmentManage = "catalog.development.manage";
    public const string MeasurementManage = "catalog.measurement.manage";
    public const string ServicesManage = "catalog.services.manage";
    public const string DefinitionsReview = "catalog.definitions.review";
    public const string BranchServicesView = "catalog.branch_services.view";
    public const string BranchServicesManage = "catalog.branch_services.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(View, PermissionLevel.Branch),
        new(DiagnosesManage, PermissionLevel.Company),
        new(DevelopmentManage, PermissionLevel.Company),
        new(MeasurementManage, PermissionLevel.Company),
        new(ServicesManage, PermissionLevel.Company),
        new(DefinitionsReview, PermissionLevel.Company),
        new(BranchServicesView, PermissionLevel.Branch),
        new(BranchServicesManage, PermissionLevel.Branch),
    ];
}
