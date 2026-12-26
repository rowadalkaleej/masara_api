using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;

namespace Notifications.Application.Features;

/// <summary>One UPDATE each, as when a user marks all of theirs read: the rows are not audited, so nothing needs them loaded.</summary>
internal sealed class NotificationMarks(NotificationsDbContext db, TimeProvider clock) : INotificationMarks
{
    public async Task MarkHandledAsync(IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<string> templateKeys, string link,
        DateTimeOffset? createdBefore = null, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        IQueryable<Notification> waiting = OfLink(userIds, templateKeys, link).Where(n => n.HandledAt == null);
        if (createdBefore is { } before)
        {
            waiting = waiting.Where(n => n.CreatedAt < before);
        }

        DateTimeOffset now = clock.GetUtcNow();
        await AmbientTransactions.EnlistAsync(db, ct);
        await waiting.ExecuteUpdateAsync(s => s.SetProperty(n => n.HandledAt, now), ct);
    }

    public async Task MarkReadAsync(Guid userId, IReadOnlyCollection<string> templateKeys, string link, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        await AmbientTransactions.EnlistAsync(db, ct);
        await OfLink([userId], templateKeys, link).Where(n => n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
    }

    private IQueryable<Notification> OfLink(IReadOnlyCollection<Guid> userIds, IReadOnlyCollection<string> templateKeys, string link) =>
        db.Notifications.Where(n => n.Link == link && userIds.Contains(n.UserId) && templateKeys.Contains(n.TemplateKey));
}
