using BuildingBlocks.Events;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Iep.Contracts;
using Iep.Contracts.Reports;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>The report of a report discussion as it is returned.</summary>
internal sealed class ReportDiscussionReads(ConversationsDbContext db, IProgressReports reports)
{
    /// <summary>Null when the conversation is of another kind.</summary>
    public async Task<ReportDiscussionDetails?> InAsync(Guid conversationId, CancellationToken ct) =>
        await db.ReportDiscussions.AsNoTracking().SingleOrDefaultAsync(d => d.ConversationId == conversationId, ct) is { } discussion
            && (await reports.GetAsync([discussion.ReportId], ct)).SingleOrDefault() is { } report
                ? new ReportDiscussionDetails(report.NewestId, report.FirstDay, report.LastDay, report.IsWithdrawn)
                : null;
}

/// <summary>Once its report is withdrawn, nobody writes in a discussion. The report is asked itself: a message that comes after the withdrawal is refused, and
/// one that comes before it is closed over by <see cref="ReportWithdrawnHandler"/>.</summary>
internal sealed class WithdrawnReportRule(ReportDiscussionReads discussions) : IWritingRule
{
    public async Task<Error?> RefusalAsync(Conversation conversation, CancellationToken ct) =>
        await discussions.InAsync(conversation.Id, ct) is { IsWithdrawn: true } ? ConversationsErrors.ReportWithdrawn : null;
}

/// <summary>Who opens the discussion of a report.</summary>
internal sealed class ReportDiscussionAccess(
    IEnumerable<IParticipantSource> sources, ConversationAccess conversations, OpeningWrites opening, IStudentDirectory students, IProgressReports reports)
{
    /// <summary>A conversation about the report that is not saved yet, and as whom the caller takes part in it: as a guardian or a Supervisor. With the first
    /// version of the report, by which the discussion is kept.</summary>
    public async Task<Result<(Conversation Conversation, Participant Author, Guid RootId)>> NewAsync(Guid reportId, CancellationToken ct)
    {
        if ((await reports.GetAsync([reportId], ct)).SingleOrDefault() is not { } report)
        {
            return ConversationsErrors.ReportNotFound;
        }

        Conversation discussion = opening.New(report.StudentId, ReportDiscussion.TitleOf(report.FirstDay, report.LastDay));
        Participant? caller = await conversations.CallerInAsync(discussion, ct);
        if (report.IsWithdrawn && await IsOneOfAsync(ParticipantSources.Supervisors))
        {
            return ConversationsErrors.ReportWithdrawn;
        }

        if (!report.IsPublished && !report.IsWithdrawn)
        {
            // Only the Supervisors and the care team know that there is a report.
            return await IsOneOfAsync(ParticipantSources.Supervisors) ? ConversationsErrors.ReportNotPublished
                : await IsOneOfAsync(ParticipantSources.CareTeamMembers) ? ConversationsErrors.ReportDiscussionNotAllowed
                : ConversationsErrors.ReportNotFound;
        }

        return caller switch
        {
            // Without the child at the school a guardian does not read the report either.
            { Source: ParticipantSources.Guardians, CanWrite: false } => ConversationsErrors.ReportNotFound,
            { Source: ParticipantSources.Guardians } => report.IsWithdrawn ? ConversationsErrors.ReportNotFound : (discussion, caller, report.RootId),
            { Source: ParticipantSources.Supervisors } => (await students.GetAsync([report.StudentId], ct)).Single().IsApplicantOrEnrolled
                ? (discussion, caller, report.RootId) : ConversationsErrors.ReportStudentLeft,
            null when !await IsOneOfAsync(ParticipantSources.CareTeamMembers) => ConversationsErrors.ReportNotFound,
            _ => ConversationsErrors.ReportDiscussionNotAllowed,
        };

        Task<bool> IsOneOfAsync(string source) => sources.Single(s => s.Key == source).IncludesCallerAsync(report.StudentId, ct);
    }
}

internal sealed class OpenReportDiscussionValidator : AbstractValidator<OpenReportDiscussionCommand>
{
    public OpenReportDiscussionValidator() => RuleFor(c => c.Message).NotEmpty().MaximumLength(Message.TextMaxLength);
}

internal sealed class OpenReportDiscussionHandler(
    ConversationsDbContext db, ReportDiscussionAccess access, ConversationAccess conversations, OpeningWrites opening, ConversationWrites writes,
    BranchInboxWrites inbox, ConversationReads reads) : ICommandHandler<OpenReportDiscussionCommand, OpenedReportDiscussion>
{
    public async Task<Result<OpenedReportDiscussion>> HandleAsync(OpenReportDiscussionCommand command, CancellationToken ct = default)
    {
        Result<(Conversation Conversation, Participant Author, Guid RootId)> asked = await access.NewAsync(command.ReportId, ct);
        if (asked.IsFailure)
        {
            return asked.Error;
        }

        // Of two who open it at once, the second one finds what the first one opened. The report can have been withdrawn while this waited.
        Guid rootId = asked.Value.RootId;
        await db.Database.LockAsync(ReportWithdrawnHandler.Lock, rootId, ct);
        asked = await access.NewAsync(command.ReportId, ct);
        if (asked.IsFailure)
        {
            return asked.Error;
        }

        if (await db.ReportDiscussions.AsNoTracking().SingleOrDefaultAsync(d => d.ReportId == rootId, ct) is { } known)
        {
            return await WriteInAsync(known.ConversationId, command.Message, ct);
        }

        (Conversation discussion, Participant author, _) = asked.Value;
        db.ReportDiscussions.Add(ReportDiscussion.For(discussion, rootId));
        Result<ConversationDetails> opened = await opening.OpenAsync(discussion, ConversationKind.ReportDiscussion, author, author, command.Message, [], ct);
        return opened.IsFailure ? opened.Error : new OpenedReportDiscussion(opened.Value!, IsNew: true);
    }

    /// <summary>As every message in a conversation. A hidden one takes none.</summary>
    private async Task<Result<OpenedReportDiscussion>> WriteInAsync(Guid conversationId, string text, CancellationToken ct)
    {
        Result<(Conversation Conversation, Participant Caller)> found = await conversations.OpenAsync(conversationId, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Conversation conversation, Participant caller) = found.Value;
        Result allowed = await conversations.MayWriteAsync(conversation, caller, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        Result<Message> written = writes.Write(conversation, caller, text, []);
        if (written.IsFailure)
        {
            return written.Error;
        }

        await inbox.ChangeLockedAsync(conversation, entry => entry.MessageWritten(caller, conversation.LastMessageAt), ct);
        await db.SaveChangesAsync(ct);
        return new OpenedReportDiscussion(await reads.DetailsAsync(conversation, caller, ct), IsNew: false);
    }
}

/// <summary>Closes the discussion of a report that was withdrawn. It takes the lock of who opens one, so a discussion that was opened in the same moment is
/// there already.</summary>
internal sealed class ReportWithdrawnHandler(ConversationsDbContext db, BranchInboxWrites inbox, TimeProvider clock) : IIntegrationEventHandler<ProgressReportWithdrawn>
{
    /// <summary>Of a report, by its first version.</summary>
    public const string Lock = "conversations.report_discussion";

    public async Task HandleAsync(ProgressReportWithdrawn e, CancellationToken ct)
    {
        await db.Database.LockAsync(Lock, e.RootId, ct);
        if (await db.Conversations.Include(c => c.Participants)
            .SingleOrDefaultAsync(c => db.ReportDiscussions.Any(d => d.ConversationId == c.Id && d.ReportId == e.RootId), ct) is { } discussion)
        {
            await inbox.ChangeAsync(discussion, entry => entry.Close(clock.GetUtcNow()), ct);
        }
    }
}

/// <summary>The discussions as the reports link to them. A hidden one is left out, like all that is in it.</summary>
internal sealed class ReportDiscussions(ConversationsDbContext db) : IReportDiscussions
{
    public async Task<IReadOnlyDictionary<Guid, Guid>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default) =>
        await db.ReportDiscussions.AsNoTracking()
            .Where(d => reportIds.Contains(d.ReportId) && db.Conversations.Any(c => c.Id == d.ConversationId && c.HiddenAt == null))
            .ToDictionaryAsync(d => d.ReportId, d => d.ConversationId, ct);
}
