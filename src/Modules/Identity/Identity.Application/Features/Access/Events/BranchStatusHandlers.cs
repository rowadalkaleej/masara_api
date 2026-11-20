using BuildingBlocks.Events;
using Identity.Domain.Access;
using Identity.Domain.Sessions;
using Identity.Infrastructure.Access;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;
using Organization.Contracts.Branches;
using Organization.Contracts.Directory;

namespace Identity.Application.Features.Access.Events;

/// <summary>
/// A branch was deactivated: users assigned there get their permissions rebuilt on their next request, so access
/// to an inactive branch stops at once (BR-008). Users who can now work nowhere (no platform or company role,
/// and every branch role in an inactive branch) are signed out everywhere (decision D4); signing in again
/// shows them the "no branch available" page. Nothing is deleted, so reactivation restores everything.
/// </summary>
internal sealed class BranchDeactivatedHandler(
    IdentityModuleDbContext db,
    AccessStamps stamps,
    IBranchDirectory branches,
    SessionRevoker sessions) : IIntegrationEventHandler<BranchDeactivated>
{
    public async Task HandleAsync(BranchDeactivated @event, CancellationToken ct)
    {
        await stamps.BumpUsersInBranchAsync(@event.BranchId, ct);

        Guid[] activeBranches = [.. (await branches.GetAllAsync(@event.CompanyId, ct)).Where(b => b.IsActive).Select(b => b.Id)];
        List<Guid> stranded = await db.Users.AsNoTracking()
            .Where(u => db.Assignments.Any(a => a.UserId == u.Id && a.ScopeType == ScopeType.Branch && a.ScopeId == @event.BranchId))
            .Where(u => !db.Assignments.Any(a => a.UserId == u.Id
                && db.Roles.Any(r => r.Id == a.RoleId && r.IsActive)
                && (a.ScopeType != ScopeType.Branch || activeBranches.Contains(a.ScopeId!.Value))))
            .Select(u => u.Id)
            .ToListAsync(ct);

        foreach (Guid userId in stranded)
        {
            await sessions.RevokeAllAsync(userId, by: null, SessionRevokeReason.BranchAccessLost, exceptSessionId: null, ct);
        }
    }
}

internal sealed class BranchActivatedHandler(AccessStamps stamps) : IIntegrationEventHandler<BranchActivated>
{
    public Task HandleAsync(BranchActivated @event, CancellationToken ct) => stamps.BumpUsersInBranchAsync(@event.BranchId, ct);
}
