using BuildingBlocks.Pagination;
using Identity.Contracts.Users;
using Identity.Domain.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Users;

internal sealed class UserDirectory(IdentityModuleDbContext db) : IUserDirectory
{
    public Task<UserSummary?> GetAsync(Guid userId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive))
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<UserSummary>> GetManyAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        return ids.Length == 0 ? [] : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<UserSummary>> GetUsersInBranchAsync(Guid branchId, int page, int pageSize, CancellationToken ct = default)
    {
        (int p, int size) = PageResponse<UserSummary>.Normalize(page, pageSize);
        return !PageWindow.TrySkip(p, size, out int skip) ? [] : await db.Users.AsNoTracking()
            .Where(u => db.Assignments.Any(a => a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId))
            .OrderBy(u => u.FullName).Skip(skip).Take(size)
            .Select(u => new UserSummary(u.Id, u.FullName, u.Email!, u.IsActive))
            .ToListAsync(ct);
    }

    public Task<bool> HasRoleInBranchAsync(Guid userId, Guid branchId, CancellationToken ct = default) =>
        db.Assignments.AsNoTracking().AnyAsync(a => a.UserId == userId && a.ScopeType == ScopeType.Branch && a.ScopeId == branchId
            && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive), ct);
}
