using BuildingBlocks;
using Conversations.Domain;
using Conversations.Domain.Core;
using Conversations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Conversations.Application.Core;

/// <summary>Who takes part in a conversation, and as which participant. For someone who does not, the conversation does
/// not exist (404).</summary>
internal sealed class ConversationAccess(ConversationsDbContext db, IEnumerable<IParticipantSource> sources, ICurrentUser currentUser)
{
    /// <summary>The conversation, tracked, and the participant the caller takes part as.</summary>
    public async Task<(Conversation Conversation, Participant Caller)?> FindAsync(Guid id, CancellationToken ct) =>
        await db.Conversations.Include(c => c.Participants).SingleOrDefaultAsync(c => c.Id == id, ct) is { } conversation
            && await CallerInAsync(conversation, ct) is { } caller
                ? (conversation, caller)
                : null;

    public async Task<Participant?> CallerInAsync(Conversation conversation, CancellationToken ct)
    {
        Guid me = currentUser.UserId ?? Guid.Empty;
        await foreach ((Participant participant, IReadOnlyList<Guid> users) in PlaceAsync(conversation.TakingPart().Where(p => p.UserId is null || p.UserId == me),
            async source => await source.IncludesCallerAsync(conversation.StudentId, ct) ? [me] : []))
        {
            if (users.Contains(me))
            {
                return participant;
            }
        }

        return null;
    }

    /// <summary>Whether this participant can write in the conversation now, and edit and delete what they wrote.</summary>
    public async Task<Result> MayWriteAsync(Conversation conversation, Participant caller, CancellationToken ct) =>
        caller.CanWrite
            ? await sources.Single(s => s.Key == caller.Source).MayWriteAsync(conversation.StudentId, ct)
            : ConversationsErrors.ReadOnly;

    /// <summary>These participants in the order they are given, each with those of the users <paramref name="ask"/> finds in its
    /// source whom it stands for. A user found in two takes part as the first, and is left out of the second. A source is asked
    /// once, and only when a participant of it is reached.</summary>
    public async IAsyncEnumerable<(Participant Participant, IReadOnlyList<Guid> Users)> PlaceAsync(
        IEnumerable<Participant> participants, Func<IParticipantSource, Task<IReadOnlyCollection<Guid>>> ask)
    {
        HashSet<Guid> placed = [];
        Dictionary<string, IReadOnlyCollection<Guid>> asked = [];
        foreach (Participant participant in participants)
        {
            if (!asked.TryGetValue(participant.Source, out IReadOnlyCollection<Guid>? found))
            {
                asked[participant.Source] = found = await ask(sources.Single(s => s.Key == participant.Source));
            }

            yield return (participant, [.. participant.People().Among(found).Where(placed.Add)]);
        }
    }
}
