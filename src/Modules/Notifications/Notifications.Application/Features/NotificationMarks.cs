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
        IReadOnlyCollection<Guid> subjectIds, DateTimeOffset othersBefore, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        await AmbientTransactions.EnlistAsync(db, ct);
        await Those(templateKeys, link, subjectIds, othersBefore).Where(n => userIds.Contains(n.UserId) && n.HandledAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.HandledAt, now), ct);
    }

    public async Task MarkHandledExceptAsync(string templateKey, string link, IReadOnlyCollection<Guid> stillWaiting, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        await AmbientTransactions.EnlistAsync(db, ct);
        await db.Notifications
            .Where(n => n.Link == link && n.TemplateKey == templateKey && n.HandledAt == null && n.SubjectId != null && !stillWaiting.Contains(n.SubjectId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.HandledAt, now), ct);
    }

    public async Task MarkGoneAsync(string link, CancellationToken ct = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
        await AmbientTransactions.EnlistAsync(db, ct);
        await db.Notifications.Where(n => n.Link == link)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.HandledAt, n => n.HandledAt ?? now).SetProperty(n => n.Link, (string?)null), ct);
    }

    public Task MarkReadAsync(Guid userId, IReadOnlyCollection<string> templateKeys, string link, IReadOnlyCollection<Guid> subjectIds,
        DateTimeOffset othersBefore, CancellationToken ct = default) =>
        ReadAsync(Those(templateKeys, link, subjectIds, othersBefore).Where(n => n.UserId == userId), ct);

    public Task MarkReadByAllAsync(IReadOnlyCollection<string> templateKeys, string link, IReadOnlyCollection<Guid> subjectIds, DateTimeOffset othersBefore,
        CancellationToken ct = default) =>
        ReadAsync(Those(templateKeys, link, subjectIds, othersBefore), ct);

    private async Task ReadAsync(IQueryable<Notification> seen, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        await AmbientTransactions.EnlistAsync(db, ct);
        await seen.Where(n => n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
    }

    private IQueryable<Notification> Those(IReadOnlyCollection<string> templateKeys, string link, IReadOnlyCollection<Guid> subjectIds,
        DateTimeOffset othersBefore) =>
        db.Notifications.Where(n => n.Link == link && templateKeys.Contains(n.TemplateKey)
            && (n.SubjectId == null ? n.CreatedAt < othersBefore : subjectIds.Contains(n.SubjectId.Value)));
}
