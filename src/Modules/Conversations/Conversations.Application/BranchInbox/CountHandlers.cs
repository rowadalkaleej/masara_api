using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

// What the home page and the menu say is waiting for the signed-in user.

internal sealed class ListUnopenedConversationsHandler(ConversationsDbContext db, IStudentDirectory students, ICurrentUser currentUser)
    : IQueryHandler<ListUnopenedConversationsQuery, IReadOnlyList<UnopenedConversation>>
{
    public async Task<Result<IReadOnlyList<UnopenedConversation>>> HandleAsync(ListUnopenedConversationsQuery query, CancellationToken ct = default)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        Guid[] children = [.. await students.GetChildrenAsync(me, ct)];

        // New is a message of the other side that can still be read, after the caller's read mark (see ReadMark.Covers), or a report that answers a request.
        IQueryable<ReportRequestLink> newReports = LinkedReports.NewTo(db, me);
        return await db.Conversations.AsNoTracking()
            .Where(c => c.HiddenAt == null && children.Contains(c.StudentId))
            .Select(c => new
            {
                c.Id,
                c.StudentId,
                c.LastMessageAt,
                HasNewReport = newReports.Any(l => l.ConversationId == c.Id),
                HasNewMessage = db.Messages.Any(m => m.ConversationId == c.Id && m.AuthorId != me
                    && m.State != MessageState.Deleted && m.State != MessageState.Hidden
                    && c.Participants.Any(p => p.Id == m.ParticipantId && p.Source != ParticipantSources.Guardians)
                    && !db.ReadMarks.Any(r => r.ConversationId == c.Id && r.UserId == me
                        && (m.SentAt < r.MessageSentAt || m.SentAt == r.MessageSentAt && m.Id.CompareTo(r.MessageId) <= 0))),
            })
            .Where(c => c.HasNewReport || c.HasNewMessage)
            .OrderByDescending(c => c.LastMessageAt).ThenByDescending(c => c.Id)
            .Select(c => new UnopenedConversation(c.Id, c.StudentId, c.HasNewMessage))
            .ToArrayAsync(ct);
    }
}

internal sealed class CountWaitingConversationsHandler(ConversationsDbContext db, SupervisorAccess supervisors, IStudentDirectory students)
    : IQueryHandler<CountWaitingConversationsQuery, WaitingConversations>
{
    public async Task<Result<WaitingConversations>> HandleAsync(CountWaitingConversationsQuery query, CancellationToken ct = default)
    {
        if (!await supervisors.IsAssignedToAsync(query.BranchId, ct))
        {
            return ScopeErrors.NotFound;
        }

        Guid[] inBranch = [.. await students.GetIdsInBranchAsync(query.BranchId, ct)];
        Guid[] about = await db.Conversations.AsNoTracking()
            .Where(c => c.HiddenAt == null && inBranch.Contains(c.StudentId)
                && db.InboxEntries.Any(e => e.ConversationId == c.Id && e.Status == ConversationStatus.WaitingForSupervisor))
            .Select(c => c.StudentId).ToArrayAsync(ct);

        // While the student is suspended nobody can answer.
        var suspended = (await students.GetAsync(about.Distinct(), ct)).Where(s => s.IsSuspended).Select(s => s.Id).ToHashSet();
        return new WaitingConversations(about.Count(id => !suspended.Contains(id)));
    }
}
