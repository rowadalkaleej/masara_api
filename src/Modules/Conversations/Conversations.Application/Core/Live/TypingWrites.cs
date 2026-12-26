using BuildingBlocks;
using BuildingBlocks.Behaviors;
using Conversations.Contracts;
using Conversations.Domain.Core;

namespace Conversations.Application.Core.Live;

/// <summary>Tells the other participants who write that the signed-in user is writing, and when they stop. The people they
/// take part with are not told. Whether the others learn who it is, is on the participant. Someone who was added as one person
/// neither sees who is writing nor is seen writing.</summary>
internal sealed class TypingWrites(
    TypingState typing, LiveWrites live, PeopleReads people, IEnumerable<IParticipantSource> sources, AfterCommit afterCommit, ICurrentUser currentUser,
    TimeProvider clock)
{
    private Guid Me => currentUser.UserId ?? Guid.Empty;

    public void BeginAfterCommit(Conversation conversation, Participant typist) => afterCommit.Add(async () =>
    {
        if (typist.UserId is null && typing.Begin(conversation.Id, typist.Id, Me, clock.GetUtcNow()))
        {
            await TellAsync(conversation, typist, TypingState.Lasts);
        }
    });

    /// <summary>Does nothing when they were not writing. Of a participant whose people are not named the others see one sign
    /// for all of them: it ends with the last who writes.</summary>
    public void EndAfterCommit(Conversation conversation, Participant typist) => afterCommit.Add(async () =>
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (typing.End(conversation.Id, Me, now) && (IsNamed(typist) || !typing.IsAnyoneTyping(conversation.Id, typist.Id, now)))
        {
            await TellAsync(conversation, typist, TimeSpan.Zero);
        }
    });

    private static bool IsNamed(Participant typist) => typist.Visibility.HasFlag(ParticipantVisibility.NamedWhenTyping);

    private async Task TellAsync(Conversation conversation, Participant typist, TimeSpan lasts)
    {
        ConversationPerson? who = IsNamed(typist)
            ? (await people.GetAsync([Me], CancellationToken.None))[Me]
            : null;
        LiveTyping told = new(conversation.Id, sources.Single(s => s.Key == typist.Source).AuthorRole, who?.UserId, who?.FullName, who?.FullNameEn,
            (int)lasts.TotalSeconds);
        await live.TellOtherWritersAsync(conversation, typist, new LiveEvent(LiveEventNames.Typing, told), CancellationToken.None);
    }
}
