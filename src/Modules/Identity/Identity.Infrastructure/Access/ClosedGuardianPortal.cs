using Configuration.Contracts.Settings;
using Identity.Contracts.Parents;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Access;

/// <inheritdoc cref="IOnlyGuardians"/>
internal sealed class OnlyGuardians(IdentityModuleDbContext db) : IOnlyGuardians
{
    public async Task<IReadOnlySet<Guid>> AmongAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. userIds.Distinct()];
        var held = await db.Assignments.AsNoTracking().Where(a => ids.Contains(a.UserId))
            .Join(db.Roles.Where(r => r.IsActive), a => a.RoleId, r => r.Id, (a, r) => new { a.UserId, r.SystemKey }).ToListAsync(ct);
        return held.GroupBy(h => h.UserId).Where(h => PortalGrants.IsOnlyAGuardian(h.Select(r => PortalGrants.PortalOf(r.SystemKey))))
            .Select(h => h.Key).ToHashSet();
    }
}

/// <summary>Whether the closed Guardian portal keeps somebody from signing in, before there is a request of theirs for
/// <see cref="ScopeContext"/> to look at.</summary>
internal sealed class ClosedGuardianPortal(IOnlyGuardians onlyGuardians, IGuardianPortal guardianPortal)
{
    /// <summary>Whoever is only a guardian, and <paramref name="withPhone"/> everybody: that is how guardians sign in, and staff have their
    /// email.</summary>
    public async Task<bool> RefusesAsync(Guid userId, bool withPhone, CancellationToken ct) =>
        await guardianPortal.IsClosedAsync(ct) && (withPhone || (await onlyGuardians.AmongAsync([userId], ct)).Contains(userId));
}
