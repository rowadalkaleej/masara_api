using Configuration.Contracts.Settings;
using Configuration.Domain.Settings;
using Configuration.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Configuration.Infrastructure.Settings;

/// <inheritdoc cref="IGuardianPortal"/>
internal sealed class GuardianPortal(ConfigurationDbContext db) : IGuardianPortal
{
    private bool? isClosed;

    private IQueryable<GuardianPortalChange> NewestFirst => db.GuardianPortalChanges.AsNoTracking().OrderByDescending(c => c.Number);

    /// <summary>The change that applies, null while there never was one.</summary>
    public Task<GuardianPortalChange?> CurrentAsync(CancellationToken ct) => NewestFirst.FirstOrDefaultAsync(ct);

    public async Task<bool> IsClosedAsync(CancellationToken ct = default) =>
        isClosed ??= await NewestFirst.Select(c => c.Change != GuardianPortalChange.Opened).FirstOrDefaultAsync(ct);
}
