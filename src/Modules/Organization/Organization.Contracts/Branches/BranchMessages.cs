using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Organization.Contracts.Branches;

/// <summary>Branches the caller may view (<c>organization.branches.view</c>), scope-filtered.</summary>
public sealed record ListBranchesQuery(string? Search, string? City, bool? IsActive, int Page = 1, int PageSize = 50)
    : IQuery<PageResponse<BranchListItem>>;

public sealed record BranchListItem(
    Guid Id,
    string Code,
    string NameAr,
    string NameEn,
    string City,
    bool IsActive);
