using BuildingBlocks.Messaging;

namespace Conversations.Contracts;

// What is done to a whole conversation, always with a reason that stays in its audit. Only the Head Supervisor does it: 403 for
// the others who take part, 404 for anyone else.

/// <summary>Hides the whole conversation. Only the Head Supervisor still reads it, and nobody changes it any more. Nothing is
/// erased, and it is never shown again.</summary>
public sealed record HideConversationCommand(Guid ConversationId, string Reason) : ICommand;

/// <summary>The students the conversation can be moved to, by name: the others whom the guardian who opened it has access to
/// now. So nobody reads by a move what that guardian wrote about another family's child.</summary>
public sealed record ListMoveCandidatesQuery(Guid ConversationId) : IQuery<IReadOnlyList<ConversationStudent>>;

/// <summary>Makes it a conversation about another student: it leaves the guardians and the branch of the first one for those of
/// the second, with everything in it, and those who were added are removed. 409 for a student it cannot be moved
/// to.</summary>
public sealed record MoveConversationCommand(Guid ConversationId, Guid StudentId, string Reason) : ICommand;
