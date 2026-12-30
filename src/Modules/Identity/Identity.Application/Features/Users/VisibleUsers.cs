using BuildingBlocks;
using Identity.Contracts.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Users;

internal sealed class VisibleUsers(IdentityModuleDbContext db, ScopeContext scope, ICurrentUser currentUser) : IVisibleUsers
{
    public async Task<IReadOnlySet<Guid>> AmongAsync(
        Guid branchId, IReadOnlyCollection<Guid> userIds, IReadOnlySet<Guid> guardians, CancellationToken ct = default)
    {
        Guid[] others = [.. userIds.Where(id => id != currentUser.UserId)];
        HashSet<Guid> visible = others.Length == 0
            ? []
            : await (await UserVisibility.ForRecordAsync(db, scope, branchId, guardians, ct))
                .Where(u => others.Contains(u.Id)).Select(u => u.Id).ToHashSetAsync(ct);
        visible.UnionWith(userIds.Except(others));
        return visible;
    }
}
