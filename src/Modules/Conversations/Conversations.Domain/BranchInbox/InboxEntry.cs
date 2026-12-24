using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

internal enum ConversationKind : short
{
    /// <summary>Opened by a guardian to ask or tell the Supervisors something about their child.</summary>
    Question = 1,
}

internal enum ConversationStatus : short
{
    WaitingForSupervisor = 1,
    WaitingForGuardian = 2,
}

/// <summary>
/// What a conversation between guardians and Supervisors has on top of the core: its kind, and whose answer it waits
/// for. The branch is not stored: a conversation is in the inbox of the branch its student is in now.
/// </summary>
internal sealed class InboxEntry
{
    private InboxEntry()
    {
    }

    public Guid ConversationId { get; private set; }
    public ConversationKind Kind { get; private set; }
    public ConversationStatus Status { get; private set; }

    public static InboxEntry Create(Conversation conversation, ConversationKind kind, Participant firstAuthor)
    {
        InboxEntry entry = new() { ConversationId = conversation.Id, Kind = kind };
        entry.MessageWritten(firstAuthor);
        return entry;
    }

    /// <summary>The status rule: a message by one side leaves the conversation waiting for the other.</summary>
    public void MessageWritten(Participant author) => Status = author.Source == ParticipantSources.Supervisors
        ? ConversationStatus.WaitingForGuardian
        : ConversationStatus.WaitingForSupervisor;
}
