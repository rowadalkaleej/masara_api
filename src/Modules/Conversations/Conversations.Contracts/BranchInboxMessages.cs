using BuildingBlocks.Messaging;
using BuildingBlocks.Scope;
using Students.Contracts;

namespace Conversations.Contracts;

/// <summary>Closes a conversation, whomever it waits for. Closing a closed one changes nothing. For a Supervisor of the
/// branch and the Head Supervisor; 403 for the others who take part, 404 for anyone else.</summary>
public sealed record CloseConversationCommand(Guid ConversationId) : ICommand;

public sealed record WaitingConversations(int Count);

/// <summary>How many conversations in the inbox of the branch wait for a Supervisor, overdue or not. For the Supervisors of the
/// branch only: 404 for everyone else, also for the Head Supervisor and the others who read the inbox.</summary>
[RequiresPermission(StudentsPermissions.StudentsView)]
public sealed record CountWaitingConversationsQuery(Guid BranchId) : IQuery<WaitingConversations>, IBranchScoped;

/// <summary>A conversation that has waited for a Supervisor longer than the response time, and since when it waits.</summary>
public sealed record OverdueConversation(Guid Id, ConversationStudent Student, string Title, DateTimeOffset WaitingSince);

/// <summary>What other modules ask to show what a branch has to attend to.</summary>
public interface IOverdueConversations
{
    /// <summary>The overdue conversations in the inbox of the branch now, the one that waits longest first. Whoever asks
    /// decides who may see them: guardians never do.</summary>
    Task<IReadOnlyList<OverdueConversation>> GetAsync(Guid branchId, CancellationToken ct = default);
}

/// <summary>How many working days a conversation may wait for a Supervisor before it is overdue, in the whole school. Null
/// when it was left empty: nothing becomes overdue. <paramref name="Version"/> is the <c>If-Match</c> token of a change, 0
/// while nobody has set it.</summary>
public sealed record ResponseTime(int? WorkingDays, uint Version);

/// <summary>For any Supervisor and the Head Supervisor; 403 for everyone else.</summary>
public sealed record GetResponseTimeQuery : IQuery<ResponseTime>;

/// <summary>Sets the response time of the whole school: a whole number above zero, or null to leave it empty. For any
/// Supervisor and the Head Supervisor; 403 for everyone else.</summary>
public sealed record SetResponseTimeCommand(int? WorkingDays, uint? ExpectedVersion) : ICommand<ResponseTime>;
