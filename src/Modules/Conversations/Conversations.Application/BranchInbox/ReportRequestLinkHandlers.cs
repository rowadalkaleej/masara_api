using BuildingBlocks;
using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Conversations.Application.Core;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using Iep.Contracts;
using Iep.Contracts.Reports;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using SharedKernel;

namespace Conversations.Application.BranchInbox;

/// <summary>The lines of the reports that are linked to a request.</summary>
internal sealed class ReportRequestReads(ConversationsDbContext db, IProgressReports reports, PeopleReads people)
{
    /// <summary>None when the conversation is of another kind.</summary>
    public async Task<ConversationLine[]> LinesAsync(Guid conversationId, CancellationToken ct) =>
        await LinesOfAsync(await db.ReportRequestLinks.AsNoTracking()
            .Where(l => l.ConversationId == conversationId && l.RemovedAt == null).OrderBy(l => l.LinkedAt).ToArrayAsync(ct), ct);

    public async Task<ConversationLine> LineAsync(ReportRequestLink link, CancellationToken ct) => (await LinesOfAsync([link], ct)).Single();

    private async Task<ConversationLine[]> LinesOfAsync(ReportRequestLink[] links, CancellationToken ct)
    {
        if (links.Length == 0)
        {
            return [];
        }

        var about = (await reports.GetAsync([.. links.Select(l => l.ReportId).Distinct()], ct)).ToDictionary(r => r.Id);
        Dictionary<Guid, ConversationPerson> named = await people.GetAsync(links.Select(l => l.LinkedBy).Distinct(), ct);
        return
        [
            .. links.Where(l => about.ContainsKey(l.ReportId)).Select(l => new ConversationLine(
                $"{l.Id}-linked", "ReportLinked", null, named.GetValueOrDefault(l.LinkedBy), l.LinkedAt, Report: ReportOf(about[l.ReportId]))),
        ];
    }

    private static ConversationLineReport ReportOf(ProgressReportReference report) => new(report.NewestId, report.FirstDay, report.LastDay, report.IsWithdrawn);
}

/// <summary>What a Supervisor does with the reports of a request. The handler saves.</summary>
internal sealed class ReportRequestWrites(
    ConversationsDbContext db, ConversationAccess access, BranchInboxWrites inbox, LiveWrites live, TimeProvider clock)
{
    /// <summary>The request, opened for the change, for a Supervisor.</summary>
    public async Task<Result<Conversation>> OpenAsync(Guid id, CancellationToken ct)
    {
        Result<(Conversation Conversation, Participant Caller)> opened = await access.OpenAsync(id, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        (Conversation conversation, Participant caller) = opened.Value;
        if (!ReportRequest.MayBeAnsweredBy(caller))
        {
            return ConversationsErrors.AnsweringRequestNotAllowed;
        }

        Result allowed = await access.MayWriteAsync(conversation, caller, ct);
        return allowed.IsFailure ? allowed.Error
            : await db.InboxEntries.AnyAsync(e => e.ConversationId == id && e.Kind == ConversationKind.ReportRequest, ct) ? conversation
            : ConversationsErrors.NotAReportRequest;
    }

    /// <summary>Puts the report in the request, which is locked. It is an answer like a message of a Supervisor.</summary>
    /// <param name="rootId">Of the first version of the report.</param>
    /// <param name="publishedId">The report whose publishing links it; null by hand.</param>
    public async Task<ReportRequestLink> LinkAsync(Conversation request, Guid rootId, Guid by, Guid? publishedId, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        var link = ReportRequestLink.Of(request, rootId, by, now);
        db.ReportRequestLinks.Add(link);
        request.CountAsMessage(now);
        db.Outbox().Enqueue(new ReportLinkedToRequest(Guid.CreateVersion7(), now, request.Id, link.Id, publishedId));
        TellAfterCommit(request);
        await inbox.ChangeLockedAsync(request, entry => entry.MessageWritten(SupervisorsOf(request), now), ct);
        return link;
    }

    public void TellAfterCommit(Conversation request) =>
        live.TellAfterCommit(request, LiveEventNames.ReportsChanged, new LiveReportsChanged(request.Id, request.LastMessageAt));

    public static Participant SupervisorsOf(Conversation request) => request.Participants.Single(p => p.Source == ParticipantSources.Supervisors);
}

internal sealed class LinkReportHandler(
    ConversationsDbContext db, ReportRequestWrites requests, ReportRequestReads reads, IProgressReports reports, ICurrentUser currentUser)
    : ICommandHandler<LinkReportCommand, ConversationLine>
{
    public async Task<Result<ConversationLine>> HandleAsync(LinkReportCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await requests.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        Conversation request = opened.Value!;
        if ((await reports.GetAsync([command.ReportId], ct)).SingleOrDefault() is not { } report || report.StudentId != request.StudentId)
        {
            return ConversationsErrors.RequestedReportNotFound;
        }

        if (!report.IsPublished)
        {
            return report.IsWithdrawn ? ConversationsErrors.RequestedReportWithdrawn : ConversationsErrors.RequestedReportNotPublished;
        }

        if (await db.ReportRequestLinks.AnyAsync(l => l.ConversationId == request.Id && l.ReportId == report.RootId && l.RemovedAt == null, ct))
        {
            return ConversationsErrors.ReportAlreadyLinked;
        }

        ReportRequestLink link = await requests.LinkAsync(request, report.RootId, currentUser.UserId ?? Guid.Empty, publishedId: null, ct);
        await db.SaveChangesAsync(ct);
        return await reads.LineAsync(link, ct);
    }
}

internal sealed class RemoveReportLinkHandler(
    ConversationsDbContext db, ReportRequestWrites requests, IProgressReports reports, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<RemoveReportLinkCommand>
{
    public async Task<Result> HandleAsync(RemoveReportLinkCommand command, CancellationToken ct = default)
    {
        Result<Conversation> opened = await requests.OpenAsync(command.ConversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        Conversation request = opened.Value!;
        if ((await reports.GetAsync([command.ReportId], ct)).SingleOrDefault() is not { } report
            || await db.ReportRequestLinks.SingleOrDefaultAsync(l => l.ConversationId == request.Id && l.ReportId == report.RootId && l.RemovedAt == null, ct) is not { } link)
        {
            return ConversationsErrors.ReportLinkNotFound;
        }

        (Guid by, DateTimeOffset now) = (currentUser.UserId ?? Guid.Empty, clock.GetUtcNow());
        link.Remove(by, now);
        db.AuditEntries.Add(ConversationAuditEntry.CreateForReport(request, report.NewestId, report.FirstDay, report.LastDay, by, now));
        db.Outbox().Enqueue(new ReportLinkRemoved(Guid.CreateVersion7(), now, request.Id, link.Id));
        requests.TellAfterCommit(request);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Tells of a linked report whoever is told of a message of the Supervisor who linked it, unless the link was removed or the report withdrawn by then.
/// When the publishing linked it, the guardians learn only from this that the report is published: so not who opened it by now, but also who published it. When it
/// cannot be told here, the IEP module tells them.</summary>
internal sealed class ReportLinkedHandler(ConversationsDbContext db, ToldWrites told, IProgressReports reports, TimeProvider clock)
    : IIntegrationEventHandler<ReportLinkedToRequest>
{
    public async Task HandleAsync(ReportLinkedToRequest e, CancellationToken ct)
    {
        if (!await TellAsync(e, ct) && e.PublishedReportId is { } published)
        {
            db.Outbox().Enqueue(new RequestedReportNotTold(Guid.CreateVersion7(), clock.GetUtcNow(), published));
        }
    }

    /// <returns>False when there is nothing to tell of in the request any more.</returns>
    private async Task<bool> TellAsync(ReportLinkedToRequest e, CancellationToken ct)
    {
        if (await db.ReportRequestLinks.AsNoTracking().SingleOrDefaultAsync(l => l.Id == e.LinkId && l.RemovedAt == null, ct) is not { } link
            || (await reports.GetAsync([link.ReportId], ct)).SingleOrDefault() is not { IsPublished: true })
        {
            return false;
        }

        Conversation request = await db.Conversations.AsNoTracking().Include(c => c.Participants).SingleAsync(c => c.Id == e.ConversationId, ct);
        return await told.TellAsync(
            request,
            new Told(
                ReportRequestWrites.SupervisorsOf(request).Id, link.LinkedBy, link.LinkedAt, link.Id, NotificationTemplateKeys.ConversationRequestedReportReady,
                EveryGuardianBut: e.PublishedReportId is null ? null : [.. (await reports.GetOpenedByAsync([link.ReportId], ct))[link.ReportId]]),
            ct);
    }
}

/// <summary>Who opened the report does not have to open what they were told of it in a request as well.</summary>
internal sealed class LinkedReportOpenedHandler(ConversationsDbContext db, IProgressReports reports, INotificationMarks marks)
    : IIntegrationEventHandler<ProgressReportOpened>
{
    public async Task HandleAsync(ProgressReportOpened e, CancellationToken ct)
    {
        if ((await reports.GetAsync([e.ReportId], ct)).SingleOrDefault() is not { } report)
        {
            return;
        }

        foreach (ReportRequestLink link in await db.ReportRequestLinks.AsNoTracking().Where(l => l.ReportId == report.RootId).ToArrayAsync(ct))
        {
            await marks.MarkReadAsync(
                e.GuardianId, [NotificationTemplateKeys.ConversationRequestedReportReady], $"/conversations/{link.ConversationId}", [link.Id], e.OccurredAtUtc, ct);
        }
    }
}

/// <summary>What anybody was told of a report in a request is read once the report is withdrawn: there is nothing more to open.</summary>
internal sealed class LinkedReportWithdrawnHandler(ConversationsDbContext db, INotificationMarks marks) : IIntegrationEventHandler<ProgressReportWithdrawn>
{
    public async Task HandleAsync(ProgressReportWithdrawn e, CancellationToken ct)
    {
        foreach (ReportRequestLink link in await db.ReportRequestLinks.AsNoTracking().Where(l => l.ReportId == e.RootId).ToArrayAsync(ct))
        {
            await marks.MarkReadByAllAsync(
                [NotificationTemplateKeys.ConversationRequestedReportReady], $"/conversations/{link.ConversationId}", [link.Id], e.OccurredAtUtc, ct);
        }
    }
}

/// <summary>The same once the report is out of the request.</summary>
internal sealed class ReportLinkRemovedHandler(INotificationMarks marks) : IIntegrationEventHandler<ReportLinkRemoved>
{
    public Task HandleAsync(ReportLinkRemoved e, CancellationToken ct) => marks.MarkReadByAllAsync(
        [NotificationTemplateKeys.ConversationRequestedReportReady], $"/conversations/{e.ConversationId}", [e.LinkId], e.OccurredAtUtc, ct);
}

/// <summary>Whoever was shown the request has seen the reports in it, and does not have to open what they were told of them.</summary>
internal sealed class ReportRequestReadHandler(ConversationsDbContext db, INotificationMarks marks) : IIntegrationEventHandler<ConversationRead>
{
    public async Task HandleAsync(ConversationRead e, CancellationToken ct)
    {
        Guid[] shown = await db.ReportRequestLinks.Where(l => l.ConversationId == e.ConversationId && l.LinkedAt <= e.OccurredAtUtc).Select(l => l.Id).ToArrayAsync(ct);
        if (shown.Length > 0)
        {
            await marks.MarkReadAsync(e.UserId, NotificationTemplateKeys.OfConversations, $"/conversations/{e.ConversationId}", shown, e.OccurredAtUtc, ct);
        }
    }
}

/// <summary>So that the Head Supervisor follows a request that they answered with a report, as one they wrote in, and that a report is new to a guardian until
/// they read the request.</summary>
internal sealed class LinkedReports(ConversationsDbContext db, ConversationAccess access, TimeProvider clock) : ICountsAsMessage
{
    public async Task<IReadOnlyCollection<Guid>> GetAuthorsAsync(Guid conversationId, DateTimeOffset before, CancellationToken ct) =>
        await db.ReportRequestLinks.Where(l => l.ConversationId == conversationId && l.LinkedAt < before).Select(l => l.LinkedBy).Distinct().ToArrayAsync(ct);

    public async Task ReadAsync(Guid conversationId, Guid userId, CancellationToken ct)
    {
        // Most calls have nothing new here, and take no lock.
        IQueryable<ReportRequestLink> unread = NewTo(db, userId).Where(l => l.ConversationId == conversationId);
        if (!await unread.AnyAsync(ct))
        {
            return;
        }

        await access.LockAsync(conversationId, ct);
        if (await db.ReportRequestReads.SingleOrDefaultAsync(r => r.ConversationId == conversationId && r.UserId == userId, ct) is { } read)
        {
            read.ReadAgain(clock.GetUtcNow());
        }
        else
        {
            db.ReportRequestReads.Add(ReportRequestRead.Create(conversationId, userId, clock.GetUtcNow()));
        }
    }

    /// <summary>The links that were not removed, and that somebody else made since this user last read the request.</summary>
    public static IQueryable<ReportRequestLink> NewTo(ConversationsDbContext db, Guid userId) =>
        db.ReportRequestLinks.Where(l => l.RemovedAt == null && l.LinkedBy != userId
            && !db.ReportRequestReads.Any(r => r.ConversationId == l.ConversationId && r.UserId == userId && r.ReadAt >= l.LinkedAt));
}

/// <summary>The requests as the IEP module asks for them, to make a report for one.</summary>
internal sealed class ReportRequests(ConversationsDbContext db) : IReportRequests
{
    public async Task<IReadOnlyDictionary<Guid, Guid>> GetStudentsAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default) =>
        await db.Conversations.AsNoTracking()
            .Where(c => requestIds.Contains(c.Id) && c.HiddenAt == null
                && db.InboxEntries.Any(e => e.ConversationId == c.Id && e.Kind == ConversationKind.ReportRequest))
            .ToDictionaryAsync(c => c.Id, c => c.StudentId, ct);
}

/// <summary>Links a report that was made for a request there, once it is published. Not when the request was hidden or moved to another student since, nor when
/// the report was linked by hand meanwhile, removed after that or not, or was withdrawn, nor while the student is suspended: it is an answer, and nobody writes
/// one then. A Supervisor links it by hand afterwards. Only this handler knows whether it was linked, so it says when it was not.</summary>
internal sealed class RequestedReportPublishedHandler(
    ConversationsDbContext db, ConversationAccess access, ReportRequestWrites requests, IProgressReports reports, TimeProvider clock)
    : IIntegrationEventHandler<ProgressReportPublished>
{
    public async Task HandleAsync(ProgressReportPublished e, CancellationToken ct)
    {
        if (e.ReportRequestId is not { } id)
        {
            return;
        }

        await access.LockAsync(id, ct);
        if (await db.Conversations.Include(c => c.Participants).SingleOrDefaultAsync(c => c.Id == id, ct) is { IsHidden: false } request
            && request.StudentId == e.StudentId
            && (await access.MayChangeAsync(request, ct)).IsSuccess
            && (await reports.GetAsync([e.ReportId], ct)).SingleOrDefault() is { IsPublished: true } report
            && !await db.ReportRequestLinks.AnyAsync(l => l.ConversationId == id && l.ReportId == report.RootId, ct))
        {
            await requests.LinkAsync(request, report.RootId, e.By, e.ReportId, ct);
        }
        else
        {
            db.Outbox().Enqueue(new RequestedReportNotTold(Guid.CreateVersion7(), clock.GetUtcNow(), e.ReportId));
        }
    }
}
