using BuildingBlocks;
using BuildingBlocks.Outbox;
using Conversations.Application.Core.Live;
using Conversations.Contracts;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>Records how far the signed-in user has read, and when they first read each message the others wrote,
/// while its text could be read. The handler saves.</summary>
internal sealed class ReadMarkWrites(
    ConversationsDbContext db, ConversationAccess access, PeopleReads people, LiveWrites live, ICurrentUser currentUser, TimeProvider clock)
{
    /// <summary>Their notifications of the conversation are read with it. All there is to do for someone whose reading is not
    /// recorded.</summary>
    public void TellOwnNotifications(Guid conversationId) =>
        db.Outbox().Enqueue(new ConversationRead(Guid.CreateVersion7(), clock.GetUtcNow(), conversationId, currentUser.UserId ?? Guid.Empty));

    public async Task<Result> ReadUpToAsync(Guid conversationId, Guid messageId, CancellationToken ct)
    {
        var upTo = await db.Messages.AsNoTracking().Where(m => m.Id == messageId && m.ConversationId == conversationId)
            .Select(m => new { m.Id, m.SentAt }).SingleOrDefaultAsync(ct);
        if (upTo is null)
        {
            return ConversationsErrors.MessageNotFound;
        }

        Guid me = currentUser.UserId ?? Guid.Empty;
        IQueryable<ReadMark> mine = db.ReadMarks.Where(m => m.ConversationId == conversationId && m.UserId == me);

        // Most calls repeat what is known, and take no lock.
        if (await mine.AsNoTracking().SingleOrDefaultAsync(ct) is { } known && known.Covers(upTo.Id, upTo.SentAt))
        {
            return Result.Success();
        }

        Result<(Conversation, Participant)> opened = await access.OpenFoundAsync(conversationId, ct);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        (Conversation conversation, Participant reader) = opened.Value;
        if (!reader.Visibility.HasFlag(ParticipantVisibility.ReadingIsRecorded))
        {
            return Result.Success();
        }

        ReadMark? mark = await mine.SingleOrDefaultAsync(ct);
        if (mark?.Covers(upTo.Id, upTo.SentAt) == true)
        {
            return Result.Success();
        }

        // A message that is deleted or hidden by now is not read any more: there is only a line in its place.
        IQueryable<Message> covered = db.Messages.Where(m => m.ConversationId == conversation.Id && m.ParticipantId != reader.Id && m.AuthorId != me
            && m.State != MessageState.Deleted && m.State != MessageState.Hidden
            && (m.SentAt < upTo.SentAt || m.SentAt == upTo.SentAt && m.Id.CompareTo(upTo.Id) <= 0));
        if (mark is null)
        {
            db.ReadMarks.Add(ReadMark.Create(conversation.Id, me, upTo.Id, upTo.SentAt));
        }
        else
        {
            (Guid lastId, DateTimeOffset lastSentAt) = (mark.MessageId, mark.MessageSentAt);
            covered = covered.Where(m => m.SentAt > lastSentAt || m.SentAt == lastSentAt && m.Id.CompareTo(lastId) > 0);
            mark.MoveTo(upTo.Id, upTo.SentAt);
        }

        TellOwnNotifications(conversation.Id);
        Guid[] read = await covered.Select(m => m.Id).ToArrayAsync(ct);
        if (read.Length > 0)
        {
            DateTimeOffset now = clock.GetUtcNow();
            db.MessageReads.AddRange(read.Select(id => MessageRead.Create(id, me, now)));
            ConversationPerson who = (await people.GetAsync([me], ct))[me];
            LiveEvent told = new(LiveEventNames.MessagesRead, new LiveMessagesRead(conversation.Id, upTo.Id, me, who.FullName, who.FullNameEn, now));
            live.TellAfterCommit(conversation, other => other.Id != reader.Id && other.Visibility.HasFlag(ParticipantVisibility.SeesReading) ? told : null);
        }

        return Result.Success();
    }
}
