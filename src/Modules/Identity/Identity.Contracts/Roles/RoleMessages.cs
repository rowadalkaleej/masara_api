using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Identity.Contracts.Access;
using Identity.Contracts.Audit;

namespace Identity.Contracts.Roles;

public sealed record ListRolesQuery(string? Search, AccessLevel? Level, bool? IsActive, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<RoleListItem>>;

public sealed record GetRoleQuery(Guid RoleId) : IQuery<RoleDetails>;

public sealed record CreateRoleCommand(string NameAr, string NameEn, string? Description, AccessLevel Level, IReadOnlyList<string> Permissions)
    : ICommand<RoleDetails>;

public sealed record UpdateRoleCommand(Guid RoleId, string NameAr, string NameEn, string? Description, uint? ExpectedVersion)
    : ICommand<RoleDetails>;

/// <summary>Full replace of a role's permissions; the diff is recorded (BR-IAM-004).</summary>
public sealed record ReplaceRolePermissionsCommand(Guid RoleId, IReadOnlyList<string> Permissions, uint? ExpectedVersion)
    : ICommand<RoleDetails>;

public sealed record DeactivateRoleCommand(Guid RoleId) : ICommand;

public sealed record ActivateRoleCommand(Guid RoleId) : ICommand;

public sealed record GetRoleHistoryQuery(Guid RoleId, int Page = 1, int PageSize = 20) : IQuery<PageResponse<AuditEntry>>;

public sealed record GetPermissionCatalogQuery : IQuery<PermissionCatalogResponse>;

public sealed record RoleListItem(
    Guid Id,
    string NameAr,
    string NameEn,
    string? Description,
    AccessLevel Level,
    bool IsSystem,
    string? SystemKey,
    bool IsActive,
    int UserCount,
    int PermissionCount);

public sealed record RoleDetails(
    Guid Id,
    string NameAr,
    string NameEn,
    string? Description,
    AccessLevel Level,
    bool IsSystem,
    string? SystemKey,
    bool IsActive,
    bool IsEditable,
    IReadOnlyList<string> Permissions,
    int UserCount,
    DateTimeOffset CreatedAt,
    uint Version);

/// <summary>The catalog grouped for the Role Permissions screen: module → group → permissions.</summary>
public sealed record PermissionCatalogResponse(IReadOnlyList<PermissionModule> Modules);

public sealed record PermissionModule(string Module, string LabelKey, IReadOnlyList<PermissionGroup> Groups);

public sealed record PermissionGroup(string Group, string LabelKey, IReadOnlyList<PermissionItem> Permissions);

/// <param name="IsOrganizationAdministratorOnly">No role can be given it: only the Organization Administrator has it.</param>
public sealed record PermissionItem(string Code, AccessLevel MinimumLevel, string LabelKey, bool IsOrganizationAdministratorOnly);
