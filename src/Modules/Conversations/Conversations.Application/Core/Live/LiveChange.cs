using Conversations.Contracts;
using Conversations.Domain.Core;

namespace Conversations.Application.Core.Live;

/// <summary>Something to tell on live connections. What each user is told, if anything, is worked out for each connection
/// when it is their turn (see <see cref="LiveReads"/>).</summary>
internal abstract record LiveChange
{
    /// <summary>Whether the Guardian portal was closed when the change was handed out, asked once for all connections.</summary>
    public bool IsPortalClosed { get; init; }
}

/// <summary>Nothing came for a while.</summary>
internal sealed record NoChange : LiveChange
{
    public static readonly NoChange Instance = new();
}

/// <summary>A change of one conversation. <see cref="EventFor"/> gives the event for someone who takes part as the given
/// participant, or null when they are not told.</summary>
internal sealed record ConversationChange(Guid ConversationId, Func<Participant, LiveEvent?> EventFor, ToldOnLeaving? OnLeaving = null) : LiveChange;

/// <summary>What a user is told whom a change left without a part in the conversation. Nothing of the conversation but that it
/// changed.</summary>
internal sealed record ToldOnLeaving(Guid UserId, LiveEvent Event);

/// <summary>A conversation went out of reach of some, or of all but a few, and may have come within reach of others.
/// <see cref="Before"/> are all who may have had it: each of them is told that it is gone, also when they still have it, and
/// then reads it again. <see cref="Gained"/> is for the others who have it now.</summary>
internal sealed record ReachChange(Guid ConversationId, IReadOnlySet<Guid> Before, LiveEvent Gone, LiveEvent? Gained) : LiveChange;

/// <summary>A user came online or went offline. Told to whoever sees their presence in one of these conversations, as it is
/// when it is sent.</summary>
internal sealed record PresenceChange(Guid UserId, IReadOnlyList<Guid> ConversationIds) : LiveChange;
