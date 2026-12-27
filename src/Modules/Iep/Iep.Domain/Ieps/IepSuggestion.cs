using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>What was suggested. Stored by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum SuggestionKind
{
    SupportService,
    Accommodation,
}

/// <summary>Stored by name. The audit log shows the numbers, so a new one goes last.</summary>
internal enum SuggestionStatus
{
    Waiting,
    Approved,
    Rejected,
}

/// <summary>That somebody suggested a part for an IEP, and what a Supervisor decided. It is the same for every kind of part. What
/// was suggested is a row of its own kind that names this one, and is part of the IEP only once this is approved.</summary>
internal sealed class IepSuggestion : IAuditable
{
    private IepSuggestion()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public SuggestionKind Kind { get; private set; }
    public SuggestionStatus Status { get; private set; }
    public Guid SuggestedBy { get; private set; }
    public DateTimeOffset SuggestedAt { get; private set; }

    /// <summary>Null while it waits, and when the system rejected it.</summary>
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>Why it was rejected; null when nobody wrote it.</summary>
    [AuditIgnore]
    public string? Reason { get; private set; }

    /// <summary>In place of the reason, when the system rejected it.</summary>
    public SystemRejection? RejectCode { get; private set; }

    public static IepSuggestion Of(Guid iepId, SuggestionKind kind, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        IepId = iepId,
        Kind = kind,
        Status = SuggestionStatus.Waiting,
        SuggestedBy = by,
        SuggestedAt = now,
    };

    public void Approve(Guid by, DateTimeOffset now) => (Status, DecidedBy, DecidedAt) = (SuggestionStatus.Approved, by, now);

    public void Reject(string? reason, Guid by, DateTimeOffset now) =>
        (Status, Reason, DecidedBy, DecidedAt) = (SuggestionStatus.Rejected, reason, by, now);

    /// <summary>By the system, because the IEP ended while it waited.</summary>
    public void RejectAsEnded(DateTimeOffset now) =>
        (Status, RejectCode, DecidedAt) = (SuggestionStatus.Rejected, SystemRejection.IepEnded, now);
}
