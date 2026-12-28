using BuildingBlocks;
using Configuration.Contracts.Settings;
using Identity.Contracts.Parents;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;

namespace Notifications.Application.Features;

/// <summary>The caller's own notifications as they may see them now.</summary>
internal sealed class MyNotificationReads(NotificationsDbContext db, IParentAccounts accounts, IGuardianPortal guardianPortal, ICurrentUser currentUser)
{
    /// <summary>While the Guardian portal is closed, a guardian who is staff too gets theirs without what they were told as a guardian.
    /// Nothing is lost: it is there again, as unread as it was, once the portal is open.</summary>
    public async Task<IQueryable<Notification>> MineAsync(CancellationToken ct)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        IQueryable<Notification> mine = db.Notifications.Where(n => n.UserId == me);

        // Asked for the role, because the old messages of staff are marked as for a guardian too: nothing said then to whom they went.
        return await guardianPortal.IsClosedAsync(ct) && (await accounts.GetManyAsync([me], ct)).Any(a => a.HasParentRole)
            ? mine.Where(n => !n.IsForGuardian)
            : mine;
    }
}
