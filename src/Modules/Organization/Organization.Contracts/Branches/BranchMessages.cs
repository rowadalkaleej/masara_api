using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Identity.Contracts;
using Identity.Contracts.Users;
using Organization.Contracts.Files;

namespace Organization.Contracts.Branches;

/// <summary>Branches the caller may view (<c>organization.branches.view</c>), scope-filtered. <paramref name="Sort"/>
/// is <c>code</c> (default), <c>name</c>, <c>city</c> or <c>createdAt</c>, with a leading <c>-</c> for descending.</summary>
public sealed record ListBranchesQuery(string? Search, string? City, bool? IsActive, int Page = 1, int PageSize = 50, string? Sort = null)
    : IQuery<PageResponse<BranchListItem>>;

public sealed record BranchListItem(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    string City,
    bool IsActive,
    Guid? ManagerUserId,
    string? ManagerName,
    string? ManagerNameEn,
    DateTimeOffset CreatedAt);

/// <summary>The distinct cities of the branches the caller may view, for the list filter.</summary>
public sealed record ListBranchCitiesQuery : IQuery<IReadOnlyList<string>>;

/// <summary>One branch (BR-ORG-002) with its manager (BR-ORG-003).</summary>
public sealed record BranchDetails(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    string City,
    string? Email,
    string? PhoneNumber,
    string? Address,
    string? LogoVersion,
    bool IsActive,
    DateTimeOffset? DeactivatedAt,
    BranchManager? Manager,
    DateTimeOffset CreatedAt,
    uint Version);

/// <summary>The branch manager. <paramref name="HasManagerRole"/> is false when the user does not hold the Branch
/// Manager role in the branch, so the screen can warn (decision D1: setting a manager grants nothing).</summary>
public sealed record BranchManager(Guid UserId, string FullName, string? FullNameEn, string Email, bool IsActive, bool HasManagerRole);

/// <summary>Creates an active branch (<c>organization.branches.create</c>). The code is upper-cased and can
/// never change (decision D5).</summary>
public sealed record CreateBranchCommand(
    string Code,
    string NameAr,
    string NameEn,
    string City,
    string? Email,
    string? PhoneNumber,
    string? Address) : ICommand<BranchDetails>;

[RequiresPermission(OrganizationPermissions.BranchesView)]
public sealed record GetBranchQuery(Guid BranchId) : IQuery<BranchDetails>, IBranchScoped;

/// <summary>A branch manager may edit their own branch (BRD §9).</summary>
[RequiresPermission(OrganizationPermissions.BranchesUpdate)]
public sealed record UpdateBranchCommand(
    Guid BranchId,
    string NameAr,
    string NameEn,
    string City,
    string? Email,
    string? PhoneNumber,
    string? Address,
    uint? ExpectedVersion) : ICommand<BranchDetails>, IBranchScoped;

[RequiresPermission(OrganizationPermissions.BranchesUpdate)]
public sealed record SetBranchLogoCommand(Guid BranchId, byte[] Content) : ICommand<BranchDetails>, IBranchScoped;

[RequiresPermission(OrganizationPermissions.BranchesUpdate)]
public sealed record RemoveBranchLogoCommand(Guid BranchId) : ICommand<BranchDetails>, IBranchScoped;

[RequiresPermission(OrganizationPermissions.BranchesView)]
public sealed record GetBranchLogoQuery(Guid BranchId) : IQuery<LogoFile>, IBranchScoped;

/// <summary>Idempotent. Users, assignments, settings and history are kept (BR-008, BR-013).</summary>
[RequiresPermission(OrganizationPermissions.BranchesManage)]
public sealed record DeactivateBranchCommand(Guid BranchId) : ICommand<BranchDetails>, IBranchScoped;

[RequiresPermission(OrganizationPermissions.BranchesManage)]
public sealed record ActivateBranchCommand(Guid BranchId) : ICommand<BranchDetails>, IBranchScoped;

/// <summary>Sets or clears the manager (BR-ORG-003). The user must be active; no role is granted (decision D1).</summary>
[RequiresPermission(OrganizationPermissions.BranchesManage)]
public sealed record SetBranchManagerCommand(Guid BranchId, Guid? UserId, uint? ExpectedVersion) : ICommand<BranchDetails>, IBranchScoped;

/// <summary>The branch's staff: users holding a role there, with those roles. <paramref name="Sort"/> is <c>name</c> (default) or
/// <c>nameEn</c>, where who has no English name stands by the other one.</summary>
[RequiresPermission(IdentityPermissions.UsersView)]
public sealed record ListBranchUsersQuery(Guid BranchId, string? Search, int Page = 1, int PageSize = 20, string? Sort = null)
    : IQuery<PageResponse<BranchUser>>, IBranchScoped;

/// <summary>Every audited change of the branch, newest first (BR-ORG-004).</summary>
[RequiresPermission(AuditPermissions.View)]
public sealed record ListBranchHistoryQuery(Guid BranchId, int Page = 1, int PageSize = 20)
    : IQuery<PageResponse<AuditEntry>>, IBranchScoped;

/// <summary>Organization-wide overview: totals and one row per branch. Callers who see branches only through a
/// branch role get 403 <c>organization.overview.organization_wide_only</c>.</summary>
public sealed record GetOrganizationOverviewQuery : IQuery<OrganizationOverview>;

public sealed record OrganizationOverview(
    int BranchCount,
    int ActiveBranchCount,
    int UserCount,
    IReadOnlyList<OverviewBranch> Branches,
    OverviewSupervision? Supervision);

/// <summary>Whether special education has the supervisors it needs: whether anybody is the Head Supervisor, and the active branches without a
/// Supervisor and those where the appointment of one waits for the Branch Manager. A branch can be in both lists. For the Organization
/// Administrator and the Platform Administrator, who appoint them; null for everyone else.</summary>
public sealed record OverviewSupervision(
    bool HasHeadSupervisor, IReadOnlyList<Guid> BranchIdsWithoutSupervisor, IReadOnlyList<Guid> BranchIdsWithWaitingAppointment);

public sealed record OverviewBranch(
    Guid Id, string Code, string NameAr, string NameEn, string City, bool IsActive, string? ManagerName, string? ManagerNameEn, int UserCount);
