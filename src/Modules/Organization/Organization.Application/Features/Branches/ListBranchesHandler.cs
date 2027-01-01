using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Scope;
using Identity.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts;
using Organization.Contracts.Branches;
using Organization.Domain.Branches;
using Organization.Infrastructure.Persistence;
using SharedKernel;

namespace Organization.Application.Features.Branches;

/// <summary>Only branches in which the caller holds <c>organization.branches.view</c> (BR-006); inactive ones
/// only for callers who may manage them (BR-008).</summary>
internal sealed class ListBranchesHandler(OrganizationDbContext db, IScopeContext scope, IUserDirectory users)
    : IQueryHandler<ListBranchesQuery, PageResponse<BranchListItem>>
{
    public async Task<Result<PageResponse<BranchListItem>>> HandleAsync(ListBranchesQuery query, CancellationToken ct = default)
    {
        (int page, int pageSize) = PageResponse<BranchListItem>.Normalize(query.Page, query.PageSize);
        Guid[] ids = [.. await scope.GetAccessibleBranchIdsAsync(OrganizationPermissions.BranchesView, ct)];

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
        if (!PageWindow.TrySkip(page, pageSize, out int skip))
        {
            return new PageResponse<BranchListItem>([], page, pageSize, total);
        }

        var rows = await Sort(branches, query.Sort).Skip(skip).Take(pageSize)
            .Select(b => new { b.Id, b.Code, b.NameAr, b.NameEn, b.City, b.IsActive, b.ManagerUserId, b.CreatedAt })
            .ToListAsync(ct);

        var managers = (await users.GetManyAsync(
                rows.Where(r => r.ManagerUserId != null).Select(r => r.ManagerUserId!.Value), ct))
            .ToDictionary(u => u.Id);

        List<BranchListItem> items = [.. rows.Select(r =>
        {
            UserSummary? manager = r.ManagerUserId is { } m ? managers.GetValueOrDefault(m) : null;
            return new BranchListItem(
                r.Id, r.Code, r.NameAr, r.NameEn, r.City, r.IsActive, r.ManagerUserId, manager?.FullName, manager?.FullNameEn, r.CreatedAt);
        })];

        return new PageResponse<BranchListItem>(items, page, pageSize, total);
    }

    /// <summary>Every order ends on the id, so paging never repeats or skips a row.</summary>
    private static IQueryable<Branch> Sort(IQueryable<Branch> branches, string? sort) =>
        (sort ?? "code").Trim().ToLowerInvariant() switch
        {
            "-code" => branches.OrderByDescending(b => b.Code).ThenBy(b => b.Id),
            "name" => branches.OrderBy(b => b.NameEn).ThenBy(b => b.Id),
            "-name" => branches.OrderByDescending(b => b.NameEn).ThenBy(b => b.Id),
            "namear" => branches.OrderBy(b => b.NameAr).ThenBy(b => b.Id),
            "-namear" => branches.OrderByDescending(b => b.NameAr).ThenBy(b => b.Id),
            "city" => branches.OrderBy(b => b.City).ThenBy(b => b.Code).ThenBy(b => b.Id),
            "-city" => branches.OrderByDescending(b => b.City).ThenBy(b => b.Code).ThenBy(b => b.Id),
            "createdat" => branches.OrderBy(b => b.CreatedAt).ThenBy(b => b.Id),
            "-createdat" => branches.OrderByDescending(b => b.CreatedAt).ThenBy(b => b.Id),
            _ => branches.OrderBy(b => b.Code).ThenBy(b => b.Id),
        };
}

internal sealed class ListBranchCitiesHandler(OrganizationDbContext db, IScopeContext scope)
    : IQueryHandler<ListBranchCitiesQuery, IReadOnlyList<string>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(ListBranchCitiesQuery query, CancellationToken ct = default)
    {
        Guid[] ids = [.. await scope.GetAccessibleBranchIdsAsync(OrganizationPermissions.BranchesView, ct)];
        List<string> cities = await db.Branches.AsNoTracking().Where(b => ids.Contains(b.Id))
            .Select(b => b.City).Distinct().OrderBy(c => c).ToListAsync(ct);
        return cities;
    }
}
