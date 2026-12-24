using BuildingBlocks;
using BuildingBlocks.Outbox;
using Conversations.Contracts;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>Adds the signed-in user's messages to conversations; the other participants are told once it is saved. The
/// handler saves.</summary>
internal sealed class ConversationWrites(ConversationsDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    /// <summary>A message in a conversation that others may be writing in at the same time. The row lock (held by the
    /// command's transaction) puts them one after the other, so whatever is worked out from the last message is right.</summary>
    public async Task<Result<Message>> WriteInOpenAsync(Conversation conversation, Participant author, string text, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM conversations.conversations WHERE \"Id\" = {conversation.Id} FOR UPDATE", ct);
        return Write(conversation, author, text);
    }

    public Result<Message> Write(Conversation conversation, Participant author, string text)
    {
        Result<Message> written = conversation.Write(author, currentUser.UserId ?? Guid.Empty, text, clock.GetUtcNow());
        if (written.IsSuccess)
        {
            Message message = written.Value!;
            db.Messages.Add(message);
            db.Outbox().Enqueue(new MessagePosted(Guid.CreateVersion7(), message.SentAt, conversation.Id, message.Id));
        }

        return written;
    }
}
