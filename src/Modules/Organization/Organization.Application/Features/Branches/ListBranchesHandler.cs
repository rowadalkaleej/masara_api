using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Scope;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts;
using Organization.Contracts.Branches;
using Organization.Domain.Branches;
using Organization.Infrastructure.Persistence;
using SharedKernel;

namespace Organization.Application.Features.Branches;

/// <summary>Only branches in which the caller holds <c>organization.branches.view</c> (BR-006).</summary>
internal sealed class ListBranchesHandler(OrganizationDbContext db, IScopeContext scope)
    : IQueryHandler<ListBranchesQuery, PageResponse<BranchListItem>>
{
    public async Task<Result<PageResponse<BranchListItem>>> HandleAsync(ListBranchesQuery query, CancellationToken ct = default)
    {
        (int page, int pageSize) = PageResponse<BranchListItem>.Normalize(query.Page, query.PageSize);
        IReadOnlySet<Guid> visible = await scope.GetAccessibleBranchIdsAsync(OrganizationPermissions.BranchesView, ct);
        Guid[] ids = [.. visible];

        IQueryable<Branch> branches = db.Branches.AsNoTracking().Where(b => ids.Contains(b.Id));
        if (Like.Contains(query.Search) is { } pattern)
        {
            branches = branches.Where(b =>
                EF.Functions.ILike(b.NameAr, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(b.NameEn, pattern, Like.EscapeCharacter)
                || EF.Functions.ILike(b.Code, pattern, Like.EscapeCharacter));
        }

        if (!string.IsNullOrWhiteSpace(query.City))
        {
            string city = query.City.Trim();
            branches = branches.Where(b => b.City == city);
        }

        if (query.IsActive is { } active)
        {
            branches = branches.Where(b => b.IsActive == active);
        }

        int total = await branches.CountAsync(ct);
        List<BranchListItem> items = PageWindow.TrySkip(page, pageSize, out int skip)
            ? await branches.OrderBy(b => b.Code).Skip(skip).Take(pageSize)
                .Select(b => new BranchListItem(b.Id, b.Code, b.NameAr, b.NameEn, b.City, b.IsActive))
                .ToListAsync(ct)
            : [];

        return new PageResponse<BranchListItem>(items, page, pageSize, total);
    }
}
