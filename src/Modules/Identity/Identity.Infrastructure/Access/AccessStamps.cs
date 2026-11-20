using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Access;

/// <summary>
/// Bumps users' <c>AccessStamp</c> so their cached permissions are rebuilt on the next request (BR-015). Set
/// based: <c>AccessStamp</c> is not audited (the cause, a role or assignment change, is).
/// </summary>
internal sealed class AccessStamps(IdentityModuleDbContext db)
{
    public Task<int> BumpUsersOfRoleAsync(Guid roleId, CancellationToken ct) =>
        db.Users
            .Where(u => db.Assignments.Any(a => a.RoleId == roleId && a.UserId == u.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessStamp, _ => Guid.NewGuid()), ct);

    public Task<int> BumpUsersInBranchAsync(Guid branchId, CancellationToken ct) =>
        db.Users
            .Where(u => db.Assignments.Any(a => a.ScopeType == Domain.Access.ScopeType.Branch && a.ScopeId == branchId && a.UserId == u.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessStamp, _ => Guid.NewGuid()), ct);

    public Task<int> BumpUserAsync(Guid userId, CancellationToken ct) =>
        db.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessStamp, _ => Guid.NewGuid()), ct);
}
