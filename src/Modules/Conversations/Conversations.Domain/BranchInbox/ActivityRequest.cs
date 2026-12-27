using Conversations.Domain.Core;
using SharedKernel;

namespace Conversations.Domain.BranchInbox;

/// <summary>A text in Arabic, in English or in both.</summary>
internal sealed record SentText(string? Ar, string? En);

/// <summary>One activity as a Supervisor sends it. The words are copies: a later change of the IEP does not change what was sent.</summary>
internal sealed record ActivityTerms(Guid ObjectiveId, SentText Objective, SentText Instruction, DateOnly? DueOn);

/// <summary>What the kind Activity request has beside its conversation: the activities, and the IEP they are for, which is known by its id
/// only.</summary>
internal sealed class ActivityRequest
{
    public const int MaxActivities = 20;
    public const int InstructionMaxLength = 2000;

    private readonly List<RequestedActivity> activities = [];

    private ActivityRequest()
    {
    }

    public Guid ConversationId { get; private set; }
    public Guid IepId { get; private set; }

    /// <summary>In any order: they are shown by <see cref="RequestedActivity.Position"/>.</summary>
    public IReadOnlyList<RequestedActivity> Activities => activities;

    public static ActivityRequest For(Conversation conversation, Guid iepId, IEnumerable<ActivityTerms> terms)
    {
        ActivityRequest request = new() { ConversationId = conversation.Id, IepId = iepId };
        request.activities.AddRange(terms.Select((t, i) => RequestedActivity.Of(conversation.Id, (short)i, t)));
        return request;
    }

    /// <summary>Whether someone who takes part as <paramref name="caller"/> marks activities done: the guardians do.</summary>
    public static bool MayBeMarkedBy(Participant caller) => caller.Source == ParticipantSources.Guardians;

    public Result<DoneMark> MarkDone(Guid activityId, Guid by, string? note, AttachmentFile? photo, DateTimeOffset now) =>
        activities.SingleOrDefault(a => a.Id == activityId) is { } activity ? activity.MarkDone(by, note, photo, now) : ConversationsErrors.ActivityNotFound;

    /// <summary>Any guardian takes a mark off, also one that another guardian set.</summary>
    public Result RemoveMark(Guid markId, Guid by, DateTimeOffset now) =>
        activities.SelectMany(a => a.Marks).SingleOrDefault(m => m.Id == markId) is { } mark ? mark.Remove(by, now) : ConversationsErrors.DoneMarkNotFound;
}

/// <summary>One activity of a request.</summary>
internal sealed class RequestedActivity
{
    private readonly List<DoneMark> marks = [];

    private RequestedActivity()
    {
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }

    /// <summary>The order they were sent in.</summary>
    public short Position { get; private set; }

    public Guid ObjectiveId { get; private set; }
    public string? ObjectiveAr { get; private set; }
    public string? ObjectiveEn { get; private set; }
    public string? InstructionAr { get; private set; }
    public string? InstructionEn { get; private set; }
    public DateOnly? DueOn { get; private set; }

    /// <summary>All there ever were: the conversation keeps saying that one was set and taken off.</summary>
    public IReadOnlyList<DoneMark> Marks => marks;

    /// <summary>The mark that stands; null while it is not done.</summary>
    public DoneMark? Done => marks.SingleOrDefault(m => m.RemovedAt is null);

    public static RequestedActivity Of(Guid conversationId, short position, ActivityTerms terms) => new()
    {
        Id = Guid.CreateVersion7(),
        ConversationId = conversationId,
        Position = position,
        ObjectiveId = terms.ObjectiveId,
        ObjectiveAr = terms.Objective.Ar,
        ObjectiveEn = terms.Objective.En,
        InstructionAr = terms.Instruction.Ar,
        InstructionEn = terms.Instruction.En,
        DueOn = terms.DueOn,
    };

    public Result<DoneMark> MarkDone(Guid by, string? note, AttachmentFile? photo, DateTimeOffset now)
    {
        if (Done is not null)
        {
            return ConversationsErrors.AlreadyDone;
        }

        var mark = DoneMark.Of(Id, by, note, photo, now);
        marks.Add(mark);
        return mark;
    }
}

/// <summary>A guardian's mark that an activity was done. It says nothing of how well: there is no score. Taking it off keeps the row, whose
/// note and photo are then read by nobody.</summary>
internal sealed class DoneMark
{
    private DoneMark()
    {
    }

    /// <summary>Also the id that its photo is opened with.</summary>
    public Guid Id { get; private set; }
    public Guid ActivityId { get; private set; }
    public Guid MarkedBy { get; private set; }
    public DateTimeOffset MarkedAt { get; private set; }

    /// <summary>As long as a message at most; null without one.</summary>
    public string? Note { get; private set; }

    // The photo, all null without one.
    public string? PhotoName { get; private set; }
    public string? PhotoContentType { get; private set; }
    public long? PhotoSize { get; private set; }
    public string? PhotoStorageKey { get; private set; }

    public Guid? RemovedBy { get; private set; }
    public DateTimeOffset? RemovedAt { get; private set; }

    public static DoneMark Of(Guid activityId, Guid by, string? note, AttachmentFile? photo, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        ActivityId = activityId,
        MarkedBy = by,
        MarkedAt = now,
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        PhotoName = photo?.FileName,
        PhotoContentType = photo?.ContentType,
        PhotoSize = photo?.Size,
        PhotoStorageKey = photo?.StorageKey,
    };

    public Result Remove(Guid by, DateTimeOffset now)
    {
        if (RemovedAt is not null)
        {
            return ConversationsErrors.DoneMarkRemoved;
        }

        (RemovedBy, RemovedAt) = (by, now);
        return Result.Success();
    }
}
