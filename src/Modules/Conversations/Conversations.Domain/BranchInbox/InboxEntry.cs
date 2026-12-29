using Conversations.Domain.Core;

namespace Conversations.Domain.BranchInbox;

internal enum ConversationKind : short
{
    /// <summary>Opened by a guardian or a Supervisor to ask or tell the other side something about the student.</summary>
    Question = 1,

    /// <summary>Opened by a Supervisor to ask the guardians to do activities at home (see <see cref="ActivityRequest"/>).</summary>
    ActivityRequest = 2,

    /// <summary>Opened by a guardian or a Supervisor from a published progress report (see <see cref="ReportDiscussion"/>).</summary>
    ReportDiscussion = 3,

    /// <summary>Opened by a guardian to ask for a progress report (see <see cref="BranchInbox.ReportRequest"/>).</summary>
    ReportRequest = 4,
}

internal enum ConversationStatus : short
{
    WaitingForSupervisor = 1,
    WaitingForGuardian = 2,

    /// <summary>The topic is finished. Everyone who takes part still reads it.</summary>
    Closed = 3,
}

/// <summary>
/// What a conversation between guardians and Supervisors has on top of the core: its kind, and whose answer it waits
/// for. The branch is not stored: a conversation is in the inbox of the branch its student is in now.
/// </summary>
internal sealed class InboxEntry
{
    /// <summary>How long a conversation waits for a guardian before it closes by itself. Fixed: no setting changes it.</summary>
    public static readonly TimeSpan ClosesAfter = TimeSpan.FromDays(14);

    private InboxEntry()
    {
    }

    public Guid ConversationId { get; private set; }
    public ConversationKind Kind { get; private set; }
    public ConversationStatus Status { get; private set; }

    /// <summary>For a Supervisor it waits since the first message of a guardian that is not answered yet: what guardians add
    /// does not start the time again. For a guardian it waits since the last message of a Supervisor. Says nothing once it
    /// is closed.</summary>
    public DateTimeOffset WaitingSince { get; private set; }

    /// <summary>Whether the Supervisors have been told that it is overdue, which they are once for each time it waits for them.
    /// It does not say whether it is overdue now: that follows from the response time and the calendar of the branch.</summary>
    public bool IsOverdueTold { get; private set; }

    /// <summary>When the Supervisors last left themselves nothing to answer: one of them wrote, or the conversation was closed or
    /// hidden. What others wrote before that has been dealt with, whatever the status says. Null until the first time.</summary>
    public DateTimeOffset? AnsweredAt { get; private set; }

    public static InboxEntry Create(Conversation conversation, ConversationKind kind, Participant firstAuthor)
    {
        InboxEntry entry = new() { ConversationId = conversation.Id, Kind = kind };
        entry.MessageWritten(firstAuthor, conversation.LastMessageAt);
        return entry;
    }

    /// <summary>Whether someone who takes part as <paramref name="caller"/> may close a conversation: the Supervisors may.</summary>
    public static bool MayBeClosedBy(Participant caller) => caller.Source == ParticipantSources.Supervisors;

    /// <summary>The status rule: a message by a guardian or a Supervisor leaves the conversation waiting for the other. A closed
    /// conversation is opened again by a guardian only: what a Supervisor adds to it leaves it closed. A message by anyone else
    /// is no question and no answer, and changes nothing. A Supervisor's is always an answer to what was there.</summary>
    public void MessageWritten(Participant author, DateTimeOffset at)
    {
        if (author.Source == ParticipantSources.Guardians && Status != ConversationStatus.WaitingForSupervisor)
        {
            Wait(ConversationStatus.WaitingForSupervisor, at);
        }
        else if (author.Source == ParticipantSources.Supervisors)
        {
            LeaveNothingToAnswer(at);
            if (Status != ConversationStatus.Closed)
            {
                Wait(ConversationStatus.WaitingForGuardian, at);
            }
        }
    }

    /// <summary>Whether a message by this author, sent then, has been dealt with. One of a Supervisor asks nothing of the others,
    /// so it never is.</summary>
    public bool HasAnswered(Participant author, DateTimeOffset sentAt) => author.Source != ParticipantSources.Supervisors && sentAt < AnsweredAt;

    /// <summary>Notes that what was written so far has been dealt with. For the rest it stays as it is.</summary>
    public void LeaveNothingToAnswer(DateTimeOffset at) => AnsweredAt = at;

    /// <summary>One that is closed already stays so: closing it again deals with what was written since.</summary>
    public void Close(DateTimeOffset at)
    {
        LeaveNothingToAnswer(at);
        Status = ConversationStatus.Closed;
        IsOverdueTold = false;
    }

    /// <summary>Notes that the Supervisors are told that it is overdue, having waited since <paramref name="waitingSince"/>.
    /// False when they were told before, or when it no longer waits for them since then.</summary>
    public bool TryMarkOverdueTold(DateTimeOffset waitingSince)
    {
        if (Status != ConversationStatus.WaitingForSupervisor || WaitingSince != waitingSince || IsOverdueTold)
        {
            return false;
        }

        IsOverdueTold = true;
        return true;
    }

    /// <summary>Closes it when no guardian has answered for <see cref="ClosesAfter"/>. What waits for a Supervisor stays open.</summary>
    public void CloseIfUnanswered(DateTimeOffset now)
    {
        if (Status == ConversationStatus.WaitingForGuardian && now - WaitingSince >= ClosesAfter)
        {
            Close(now);
        }
    }

    private void Wait(ConversationStatus status, DateTimeOffset since)
    {
        Status = status;
        WaitingSince = since;
        IsOverdueTold = false;
    }
}
