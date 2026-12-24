using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Conversations.Application.Core;

/// <summary>Whether the signed-in user takes part in a conversation, and as which participant. For someone who does not,
/// the conversation does not exist (404).</summary>
internal sealed class ConversationAccess(ConversationsDbContext db, IEnumerable<IParticipantSource> sources)
{
    /// <summary>The conversation, tracked, and the participant the caller takes part as.</summary>
    public async Task<(Conversation Conversation, Participant Caller)?> FindAsync(Guid id, CancellationToken ct) =>
        await db.Conversations.Include(c => c.Participants).SingleOrDefaultAsync(c => c.Id == id, ct) is { } conversation
            && await CallerInAsync(conversation, ct) is { } caller
                ? (conversation, caller)
                : null;

    public async Task<Participant?> CallerInAsync(Conversation conversation, CancellationToken ct)
    {
        foreach (Participant participant in conversation.Participants.OrderBy(p => p.Position))
        {
            if (await sources.Single(s => s.Key == participant.Source).IncludesCallerAsync(conversation.StudentId, ct))
            {
                return participant;
            }
        }

        return null;
    }
}
