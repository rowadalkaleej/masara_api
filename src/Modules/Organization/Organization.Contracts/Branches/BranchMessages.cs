using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Scope;
using Organization.Contracts.Companies;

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

/// <summary>The branch manager. <paramref name="HasBranchRole"/> is false when the user holds no role in the
/// branch, so the screen can warn (decision D1: setting a manager grants nothing).</summary>
public sealed record BranchManager(Guid UserId, string FullName, string Email, bool IsActive, bool HasBranchRole);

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
