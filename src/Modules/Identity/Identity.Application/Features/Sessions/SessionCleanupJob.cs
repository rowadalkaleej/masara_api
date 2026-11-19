using BuildingBlocks.Jobs;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Sessions;

/// <summary>
/// Deletes sessions that ended (expired or revoked) more than <see cref="KeepFor"/> ago. Their sign-in,
/// sign-out and revocation stay in the security events. Idempotent.
/// </summary>
internal sealed class SessionCleanupJob(IdentityModuleDbContext db, TimeProvider clock) : IPeriodicJob
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    public string Name => "identity.session-cleanup";

    public Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset cutoff = clock.GetUtcNow() - KeepFor;
        return db.Sessions
            .Where(s => s.AbsoluteExpiresAt < cutoff || s.IdleExpiresAt < cutoff || s.RevokedAt < cutoff)
            .ExecuteDeleteAsync(ct);
    }
}
