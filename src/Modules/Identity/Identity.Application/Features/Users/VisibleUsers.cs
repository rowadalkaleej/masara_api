using BuildingBlocks;
using Identity.Contracts.Parents;
using Identity.Contracts.Users;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Users;

internal sealed class VisibleUsers(IdentityModuleDbContext db, ScopeContext scope, ILinkedGuardians guardians, ICurrentUser currentUser) : IVisibleUsers
{
    public async Task<IReadOnlySet<Guid>> AmongAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] others = [.. userIds.Where(id => id != currentUser.UserId)];
        HashSet<Guid> visible = others.Length == 0
            ? []
            : await (await UserVisibility.ForAccessAsync(db, scope, guardians, ct)).Where(u => others.Contains(u.Id)).Select(u => u.Id).ToHashSetAsync(ct);
        visible.UnionWith(userIds.Except(others));
        return visible;
    }
}
