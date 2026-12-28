using BuildingBlocks;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Configuration.Contracts.Settings;
using Identity.Contracts.Parents;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Notifications.Domain;
using Notifications.Infrastructure.Persistence;
using SharedKernel;
using SharedKernel.People;
using Students.Contracts;

namespace Notifications.Application.Features;

internal sealed class ListMyNotificationsHandler(
    MyNotificationReads notifications, IStudentDirectory students, IGuardianPortal guardianPortal, ICurrentUser currentUser)
    : IQueryHandler<ListMyNotificationsQuery, MyNotifications>
{
    public async Task<Result<MyNotifications>> HandleAsync(ListMyNotificationsQuery query, CancellationToken ct = default)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        int page = Math.Max(1, query.Page);
        int size = Math.Clamp(query.PageSize, 1, 100);
        IQueryable<Notification> rows = (await notifications.MineAsync(ct)).AsNoTracking();
        int unread = await rows.CountAsync(Notification.IsUnread, ct);
        if (query.UnreadOnly)
        {
            rows = rows.Where(Notification.IsUnread);
        }

        int total = await rows.CountAsync(ct);
        List<NotificationItem> items = await rows.OrderByDescending(n => n.CreatedAt).Skip((page - 1) * size).Take(size)
            .Select(n => new NotificationItem(n.Id, n.TemplateKey, n.TitleAr, n.TitleEn, n.BodyAr, n.BodyEn, n.Link, n.StudentId, n.CreatedAt, n.ReadAt, n.HandledAt, null))
            .ToListAsync(ct);

        // Worked out on every read, because who is whose guardian changes after the notification was sent.
        // While the Guardian portal is closed they take part in every conversation as staff.
        IReadOnlySet<Guid> children = items.Exists(i => LinkPortal.IsConversation(i.Link)) && !await guardianPortal.IsClosedAsync(ct)
            ? await students.GetChildrenAsync(me, ct) : new HashSet<Guid>();
        items = [.. items.Select(i => i with { Portal = LinkPortal.Of(i.Link, i.StudentId, children) })];
        return new MyNotifications(unread, new PageResponse<NotificationItem>(items, page, size, total));
    }
}

internal sealed class MarkNotificationReadHandler(NotificationsDbContext db, IStudentDirectory students, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<MarkNotificationReadCommand>
{
    public async Task<Result> HandleAsync(MarkNotificationReadCommand command, CancellationToken ct = default)
    {
        IQueryable<Notification> mine = await ShownNotifications.OfAsync(db, students, currentUser.UserId ?? Guid.Empty, ct);
        if (await mine.SingleOrDefaultAsync(n => n.Id == command.Id, ct) is not { } notification)
        {
            return NotificationsErrors.NotificationNotFound;
        }

        notification.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class MarkAllNotificationsReadHandler(MyNotificationReads notifications, TimeProvider clock) : ICommandHandler<MarkAllNotificationsReadCommand>
{
    public async Task<Result> HandleAsync(MarkAllNotificationsReadCommand command, CancellationToken ct = default)
    {
        // One UPDATE (review fix): the rows are not audited, so nothing needs them loaded.
        DateTimeOffset now = clock.GetUtcNow();
        await (await notifications.MineAsync(ct)).Where(Notification.IsUnread)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        return Result.Success();
    }
}

internal sealed class ListTemplatesHandler(NotificationsDbContext db) : IQueryHandler<ListTemplatesQuery, IReadOnlyList<TemplateItem>>
{
    public async Task<Result<IReadOnlyList<TemplateItem>>> HandleAsync(ListTemplatesQuery query, CancellationToken ct = default) =>
        (await db.Templates.AsNoTracking().OrderBy(t => t.Key).ThenBy(t => t.Channel).ToListAsync(ct)).Select(TemplateMapping.Item).ToList();
}

internal static class TemplateMapping
{
    public static TemplateItem Item(Template t) => new(t.Id, t.Key, t.Channel.ToString(), t.TitleAr, t.TitleEn, t.BodyAr, t.BodyEn, t.IsActive, t.Version);
}

internal sealed class UpdateTemplateHandler(NotificationsDbContext db) : ICommandHandler<UpdateTemplateCommand, TemplateItem>
{
    public async Task<Result<TemplateItem>> HandleAsync(UpdateTemplateCommand command, CancellationToken ct = default)
    {
        if (await db.Templates.SingleOrDefaultAsync(t => t.Id == command.Id, ct) is not { } template)
        {
            return NotificationsErrors.TemplateNotFound;
        }

        if (command.ExpectedVersion is { } v && v != template.Version)
        {
            return ConcurrencyErrors.Conflict;
        }

        TemplateInput i = command.Input;
        List<FieldError> errors = [];
        foreach ((string field, string? value, int max) in new[]
        {
            ("titleAr", i.TitleAr, Notification.TitleMaxLength), ("titleEn", i.TitleEn, Notification.TitleMaxLength),
            ("bodyAr", i.BodyAr, Notification.BodyMaxLength), ("bodyEn", i.BodyEn, Notification.BodyMaxLength),
        })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(new(field, "validation.required", "This field is required."));
            }
            else if (value.Trim().Length > max)
            {
                errors.Add(new(field, "validation.too_long", $"At most {max} characters."));
            }
        }

        if (errors.Count > 0)
        {
            return new ValidationError(errors);
        }

        template.Update(i.TitleAr, i.TitleEn, i.BodyAr, i.BodyEn, i.IsActive);
        await db.SaveChangesAsync(ct);
        return TemplateMapping.Item(template);
    }
}

internal sealed class DeliveryReads(NotificationsDbContext db)
{
    public async Task<List<DeliveryItem>> ItemsAsync(IQueryable<Delivery> rows, CancellationToken ct)
    {
        var list = await rows.Join(db.Notifications, d => d.NotificationId, n => n.Id, (d, n) => new { d, n.UserId, n.TemplateKey }).ToListAsync(ct);
        return [.. list.Select(x => new DeliveryItem(x.d.Id, x.d.NotificationId, x.UserId, x.TemplateKey, x.d.Channel.ToString(), Mask(x.d.Channel, x.d.Destination),
            x.d.Status.ToString(), x.d.Attempts, x.d.LastError, x.d.CreatedAt, x.d.SentAt))];
    }

    private static string? Mask(Channel channel, string? destination) => destination is null ? null
        : channel == Channel.Email
            ? destination.IndexOf('@', StringComparison.Ordinal) is > 1 and var at ? destination[0] + "***" + destination[at..] : "***"
            : PhoneNumbers.Mask(destination);
}

internal sealed class ListDeliveriesHandler(NotificationsDbContext db, DeliveryReads reads) : IQueryHandler<ListDeliveriesQuery, PageResponse<DeliveryItem>>
{
    public async Task<Result<PageResponse<DeliveryItem>>> HandleAsync(ListDeliveriesQuery query, CancellationToken ct = default)
    {
        IQueryable<Delivery> rows = db.Deliveries.AsNoTracking().Where(d => d.Channel != Channel.InApp);
        if (Enum.TryParse(query.Status, true, out DeliveryStatus status))
        {
            rows = rows.Where(d => d.Status == status);
        }

        if (Enum.TryParse(query.Channel, true, out Channel channel))
        {
            rows = rows.Where(d => d.Channel == channel);
        }

        int page = Math.Max(1, query.Page);
        int size = Math.Clamp(query.PageSize, 1, 200);
        int total = await rows.CountAsync(ct);
        List<DeliveryItem> items = await reads.ItemsAsync(rows.OrderByDescending(d => d.CreatedAt).Skip((page - 1) * size).Take(size), ct);
        return new PageResponse<DeliveryItem>(items, page, size, total);
    }
}

internal sealed class RetryDeliveryHandler(NotificationsDbContext db, IStudentDirectory students, NotificationSender sender, DeliveryReads reads)
    : ICommandHandler<RetryDeliveryCommand, DeliveryItem>
{
    public async Task<Result<DeliveryItem>> HandleAsync(RetryDeliveryCommand command, CancellationToken ct = default)
    {
        if (await db.Deliveries.SingleOrDefaultAsync(d => d.Id == command.Id && d.Channel != Channel.InApp, ct) is not { } delivery)
        {
            return NotificationsErrors.DeliveryNotFound;
        }

        // One that the closed Guardian portal stopped is not sent later either.
        if (delivery.Status is not (DeliveryStatus.Sent or DeliveryStatus.PortalClosed))
        {
            Guid to = await db.Notifications.Where(n => n.Id == delivery.NotificationId).Select(n => n.UserId).SingleAsync(ct);
            if (!await (await ShownNotifications.OfAsync(db, students, to, ct)).AnyAsync(n => n.Id == delivery.NotificationId, ct))
            {
                return NotificationsErrors.StudentSuspended;
            }

            delivery.ResetAttempts();
            bool isForGuardian = await db.Notifications.Where(n => n.Id == delivery.NotificationId).Select(n => n.IsForGuardian).SingleAsync(ct);
            await sender.TrySendAsync(delivery, delivery.Channel, isForGuardian, ct);
            await db.SaveChangesAsync(ct);
        }

        return (await reads.ItemsAsync(db.Deliveries.AsNoTracking().Where(d => d.Id == delivery.Id), ct)).Single();
    }
}
