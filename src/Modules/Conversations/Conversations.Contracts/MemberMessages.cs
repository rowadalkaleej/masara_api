using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;

namespace Conversations.Contracts;

// The care team members in a conversation. Only the Supervisors of the branch and the Head Supervisor add and remove them, and
// see whom they can add: 403 for the others who take part, 404 for anyone else.

/// <summary>Whom of the student's care team the caller can add: those with access now who are not in the conversation yet, by
/// name.</summary>
public sealed record ListMemberCandidatesQuery(Guid ConversationId) : IQuery<IReadOnlyList<ConversationPerson>>;

/// <summary>Adds a member of the student's care team to this one conversation, which they are told. <paramref name="Permission"/>
/// is <c>Read</c> or <c>ReadAndWrite</c>.</summary>
public sealed record AddMemberCommand(Guid ConversationId, Guid UserId, string Permission) : ICommand<ConversationMember>;

/// <summary>Changes what an added member may do. Leaves no line in the conversation.</summary>
public sealed record SetMemberPermissionCommand(Guid ConversationId, Guid UserId, string Permission) : ICommand<ConversationMember>;

/// <summary>Ends the member's access to the conversation at once. What they wrote stays, and so does who added them and when.</summary>
public sealed record RemoveMemberCommand(Guid ConversationId, Guid UserId) : ICommand;

/// <summary>The conversations the signed-in user was added to and still has access to, the one written in last first. Empty for
/// everyone else.</summary>
public sealed record ListAddedConversationsQuery(int Page = 1, int PageSize = 20) : IQuery<PageResponse<ConversationItem>>;
