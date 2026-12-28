using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using FluentValidation;
using Iep.Contracts;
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
                ? new ReportDiscussionDetails(report.Id, report.FirstDay, report.LastDay)
                : null;
}

/// <summary>Who opens the discussion of a report.</summary>
internal sealed class ReportDiscussionAccess(
    IEnumerable<IParticipantSource> sources, ConversationAccess conversations, OpeningWrites opening, IStudentDirectory students, IProgressReports reports)
{
    /// <summary>A conversation about the report that is not saved yet, and as whom the caller takes part in it: as a guardian or a Supervisor.</summary>
    public async Task<Result<(Conversation Conversation, Participant Author)>> NewAsync(Guid reportId, CancellationToken ct)
    {
        if ((await reports.GetAsync([reportId], ct)).SingleOrDefault() is not { } report)
        {
            return ConversationsErrors.ReportNotFound;
        }

        Conversation discussion = opening.New(report.StudentId, ReportDiscussion.TitleOf(report.FirstDay, report.LastDay));
        Participant? caller = await conversations.CallerInAsync(discussion, ct);
        if (!report.IsPublished)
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
            { Source: ParticipantSources.Guardians } => (discussion, caller),
            { Source: ParticipantSources.Supervisors } => (await students.GetAsync([report.StudentId], ct)).Single().IsApplicantOrEnrolled
                ? (discussion, caller) : ConversationsErrors.ReportStudentLeft,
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
        Result<(Conversation Conversation, Participant Author)> asked = await access.NewAsync(command.ReportId, ct);
        if (asked.IsFailure)
        {
            return asked.Error;
        }

        // Of two who open it at once, the second one finds what the first one opened.
        await db.Database.LockAsync("conversations.report_discussion", command.ReportId, ct);
        if (await db.ReportDiscussions.AsNoTracking().SingleOrDefaultAsync(d => d.ReportId == command.ReportId, ct) is { } known)
        {
            return await WriteInAsync(known.ConversationId, command.Message, ct);
        }

        (Conversation discussion, Participant author) = asked.Value;
        db.ReportDiscussions.Add(ReportDiscussion.For(discussion, command.ReportId));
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

/// <summary>The discussions as the reports link to them. A hidden one is left out, like all that is in it.</summary>
internal sealed class ReportDiscussions(ConversationsDbContext db) : IReportDiscussions
{
    public async Task<IReadOnlyDictionary<Guid, Guid>> GetAsync(IReadOnlyCollection<Guid> reportIds, CancellationToken ct = default) =>
        await db.ReportDiscussions.AsNoTracking()
            .Where(d => reportIds.Contains(d.ReportId) && db.Conversations.Any(c => c.Id == d.ConversationId && c.HiddenAt == null))
            .ToDictionaryAsync(d => d.ReportId, d => d.ConversationId, ct);
}
