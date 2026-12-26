using BuildingBlocks.Events;
using Conversations.Application.Core;
using Conversations.Contracts;
using Conversations.Domain.BranchInbox;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts;
using Students.Contracts;

namespace Conversations.Application.BranchInbox;

/// <summary>Marks what the Supervisors of the branch were told about a conversation as handled. Not what the guardians, the added care team
/// members and the Head Supervisor were told: nobody deals with that for them.</summary>
internal sealed class AnsweredWrites(
    ConversationsDbContext db, IStudentDirectory students, IEnumerable<IParticipantSource> sources, INotificationMarks marks)
{
    /// <summary>By the conversation as it is now. When it waits for them again, only what they were told before that.</summary>
    /// <param name="answeredAt">A Supervisor who is a guardian of the student too is also told of the answers, with the same key. They are
    /// left with what they were told since then.</param>
    public async Task MarkHandledAsync(Guid conversationId, DateTimeOffset answeredAt, CancellationToken ct)
    {
        var conversation = await db.Conversations.AsNoTracking().Where(c => c.Id == conversationId)
            .Join(db.InboxEntries, c => c.Id, i => i.ConversationId, (c, i) => new { c.StudentId, i.Status, i.WaitingSince, IsHidden = c.HiddenAt != null })
            .SingleAsync(ct);
        if ((await students.GetAsync([conversation.StudentId], ct)).SingleOrDefault() is not { } student)
        {
            return;
        }

        DateTimeOffset? waitsAgainSince =
            conversation.Status == ConversationStatus.WaitingForSupervisor && !conversation.IsHidden ? conversation.WaitingSince : null;
        IReadOnlyCollection<Guid> supervisors = await Source(ParticipantSources.Supervisors).GetUsersToTellAsync(student, ct);
        IReadOnlyCollection<Guid> guardians = await Source(ParticipantSources.Guardians).GetUsersAsync(student, ct);
        await MarkAsync([.. supervisors.Except(guardians)], waitsAgainSince);
        await MarkAsync([.. supervisors.Intersect(guardians)], answeredAt);

        IParticipantSource Source(string key) => sources.Single(s => s.Key == key);

        Task MarkAsync(Guid[] users, DateTimeOffset? before) => marks.MarkHandledAsync(
            users, [NotificationTemplateKeys.ConversationMessagePosted, NotificationTemplateKeys.ConversationOverdue],
            $"/conversations/{conversationId}", before, ct);
    }
}

internal sealed class ConversationAnsweredHandler(AnsweredWrites writes) : IIntegrationEventHandler<ConversationAnswered>
{
    public Task HandleAsync(ConversationAnswered e, CancellationToken ct) => writes.MarkHandledAsync(e.ConversationId, e.OccurredAtUtc, ct);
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
            await writes.MarkHandledAsync(message.ConversationId, message.SentAt, ct);
        }
    }
}
