using BuildingBlocks.Jobs;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Identity.Application.Features.Auth.Password;

/// <summary>Deletes invitation and reset tokens that were used or expired more than <see cref="KeepFor"/> ago.
/// Their issue and use stay in the security events. Idempotent.</summary>
internal sealed class PasswordTokenCleanupJob(IdentityModuleDbContext db, TimeProvider clock) : IPeriodicJob
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);

    public string Name => "identity.password-token-cleanup";

    public Task RunAsync(CancellationToken ct)
    {
        DateTimeOffset cutoff = clock.GetUtcNow() - KeepFor;
        return db.PasswordResetTokens.Where(t => t.ExpiresAt < cutoff || t.UsedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
