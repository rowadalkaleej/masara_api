using BuildingBlocks;
using BuildingBlocks.Messaging;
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

        // New is a message of the other side that can still be read, after the caller's read mark (see ReadMark.Covers).
        return await db.Conversations.AsNoTracking()
            .Where(c => c.HiddenAt == null && children.Contains(c.StudentId)
                && db.Messages.Any(m => m.ConversationId == c.Id && m.AuthorId != me
                    && m.State != MessageState.Deleted && m.State != MessageState.Hidden
                    && c.Participants.Any(p => p.Id == m.ParticipantId && p.Source != ParticipantSources.Guardians)
                    && !db.ReadMarks.Any(r => r.ConversationId == c.Id && r.UserId == me
                        && (m.SentAt < r.MessageSentAt || m.SentAt == r.MessageSentAt && m.Id.CompareTo(r.MessageId) <= 0))))
            .OrderByDescending(c => c.LastMessageAt).ThenByDescending(c => c.Id)
            .Select(c => new UnopenedConversation(c.Id, c.StudentId))
            .ToArrayAsync(ct);
    }
}
