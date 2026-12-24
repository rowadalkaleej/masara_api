using BuildingBlocks;
using BuildingBlocks.Behaviors;
using Conversations.Contracts;
using Conversations.Domain.Core;

namespace Conversations.Application.Core.Live;

/// <summary>Tells the other participants that the signed-in user is writing, and when they stop. The people they take part
/// with are not told. Whether the others learn who it is, is on the participant.</summary>
internal sealed class TypingWrites(
    TypingState typing, LiveWrites live, PeopleReads people, IEnumerable<IParticipantSource> sources, AfterCommit afterCommit, ICurrentUser currentUser,
    TimeProvider clock)
{
    private Guid Me => currentUser.UserId ?? Guid.Empty;

    public void BeginAfterCommit(Conversation conversation, Participant typist) => afterCommit.Add(async () =>
    {
        if (typing.Begin(conversation.Id, Me, clock.GetUtcNow()))
        {
            await TellAsync(conversation, typist, TypingState.Lasts);
        }
    });

    /// <summary>Does nothing when they were not writing.</summary>
    public void EndAfterCommit(Conversation conversation, Participant typist) => afterCommit.Add(async () =>
    {
        if (typing.End(conversation.Id, Me, clock.GetUtcNow()))
        {
            await TellAsync(conversation, typist, TimeSpan.Zero);
        }
    });

    private async Task TellAsync(Conversation conversation, Participant typist, TimeSpan lasts)
    {
        ConversationPerson? who = typist.Visibility.HasFlag(ParticipantVisibility.NamedWhenTyping)
            ? (await people.GetAsync([Me], CancellationToken.None))[Me]
            : null;
        LiveTyping told = new(conversation.Id, sources.Single(s => s.Key == typist.Source).AuthorRole, who?.UserId, who?.FullName, who?.FullNameEn,
            (int)lasts.TotalSeconds);
        await live.TellAsync(conversation, reader => reader.Id == typist.Id ? null : new LiveEvent(LiveEventNames.Typing, told), CancellationToken.None);
    }
}