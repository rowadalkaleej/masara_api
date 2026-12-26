using BuildingBlocks.Events;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Marks what the Supervisors of the branch were told about a conversation as handled. Not what the guardians, the added care team
/// members and the Head Supervisor were told: nobody deals with that for them.</summary>
internal sealed class AnsweredWrites(
    ConversationsDbContext db, IStudentDirectory students, IEnumerable<IParticipantSource> sources, INotificationMarks marks, TimeProvider clock)
{
    /// <summary>By the conversation as it is now. A message by the rule of <see cref="InboxEntry.HasAnswered"/>: a Supervisor who is a
    /// guardian of the student too is also told of the answers, and has those to read. A reminder that it is overdue has no message: it is
    /// handled unless the conversation waits for them, and then too when it was sent before that wait began.</summary>
    public async Task MarkHandledAsync(Guid conversationId, CancellationToken ct)
    {
        var conversation = await db.Conversations.AsNoTracking().Where(c => c.Id == conversationId)
            .Join(db.InboxEntries, c => c.Id, i => i.ConversationId,
                (c, i) => new { c.StudentId, i.Status, i.WaitingSince, i.AnsweredAt, IsHidden = c.HiddenAt != null })
            .SingleAsync(ct);
        if ((await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        Guid[] answered = await db.Messages.Where(m => m.ConversationId == conversationId && m.SentAt < conversation.AnsweredAt
                && db.Set<Participant>().Any(p => p.Id == m.ParticipantId && p.Source != ParticipantSources.Supervisors))
            .Select(m => m.Id).ToArrayAsync(ct);
        bool waits = conversation.Status == ConversationStatus.WaitingForSupervisor && !conversation.IsHidden;
        await marks.MarkHandledAsync(
            await sources.Single(s => s.Key == ParticipantSources.Supervisors).GetUsersToTellAsync(student, ct),
            [NotificationTemplateKeys.ConversationMessagePosted, NotificationTemplateKeys.ConversationOverdue],
            $"/conversations/{conversationId}", answered, waits ? conversation.WaitingSince : clock.GetUtcNow(), ct);
    }
}

internal sealed class ConversationAnsweredHandler(AnsweredWrites writes) : IIntegrationEventHandler<ConversationAnswered>
{
    public Task HandleAsync(ConversationAnswered e, CancellationToken ct) => writes.MarkHandledAsync(e.ConversationId, ct);
}

/// <summary>The outbox may tell people of a message only after its answer, and after the event of that answer: then nothing else
/// would mark it.</summary>
internal sealed class AnsweredAfterTold(ConversationsDbContext db, AnsweredWrites writes) : IAfterMessageTold
{
    public async Task HandleAsync(Message message, Participant author, CancellationToken ct)
    {
        InboxEntry entry = await db.InboxEntries.AsNoTracking().SingleAsync(e => e.ConversationId == message.ConversationId, ct);
        if (entry.HasAnswered(author, message.SentAt))
        {
            await writes.MarkHandledAsync(message.ConversationId, ct);
        }
    }
}
