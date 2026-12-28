namespace Students.Domain.Erasure;

internal enum ErasureAsker : short
{
    Guardian = 1,
    Student = 2,

    /// <summary>Somebody who was a guardian and is not linked any more.</summary>
    FormerGuardian = 3,
}

internal enum ErasureDecision : short
{
    Approved = 1,
    Refused = 2,
}

/// <summary>With the numbers of <c>ErasureRefusalReason</c> in the contracts.</summary>
internal enum ErasureRefusal : short
{
    StillEnrolled = 1,
    LawSetsPeriod = 2,
    CourtCase = 3,
    RepeatedWithoutCause = 4,
    UnusualEffort = 5,
}

/// <summary>Whether the person who asked is told, as it was chosen, and what became of it.</summary>
internal enum Telling : short
{
    No = 1,
    Waiting = 2,
    Sent = 3,
    Failed = 4,
}

/// <summary>
/// Somebody asks that a student is erased before the period ends (masara_docs, ADR 1). After an erasure it stays without what names a person, on the
/// bare id of the student. So it is not audited, and says itself who did what.
/// </summary>
internal sealed class ErasureRequest
{
    public const int NameMaxLength = 200;
    public const int RelationMaxLength = 100;
    public const int ContactMaxLength = 256;
    public const int TextMaxLength = 1000;

    /// <summary>It goes out in an SMS.</summary>
    public const int ExtensionReasonMaxLength = 300;

    public const int DaysToDecide = 30;
    public const int MaxExtensionDays = 30;

    private ErasureRequest()
    {
    }

    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public ErasureAsker AskedBy { get; private set; }

    /// <summary>Null for the student, and after an erasure.</summary>
    public string? Name { get; private set; }
    public string? Relation { get; private set; }

    /// <summary>A phone number (E.164) or an e-mail address. It goes with the decision; a message that is still to be sent has its own.</summary>
    public string? Contact { get; private set; }
    public string? GuardianshipProof { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>On the clock of the student's branch.</summary>
    public DateOnly RecordedOn { get; private set; }
    public Guid? RecordedBy { get; private set; }

    /// <summary>With the extension.</summary>
    public DateOnly DueOn { get; private set; }
    public int? ExtensionDays { get; private set; }
    public string? ExtensionReason { get; private set; }
    public DateTimeOffset? ExtendedAt { get; private set; }
    public Guid? ExtendedBy { get; private set; }
    public Telling? ExtensionTelling { get; private set; }
    public ErasureDecision? Decision { get; private set; }
    public ErasureRefusal? RefusalReason { get; private set; }
    public string? DecisionNote { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public Telling? DecisionTelling { get; private set; }
    public uint Version { get; private set; }

    public static ErasureRequest Record(
        Guid studentId, ErasureAsker askedBy, string? name, string? relation, string? contact, string? guardianshipProof, DateOnly today, Guid? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        StudentId = studentId,
        AskedBy = askedBy,
        Name = Trim(name),
        Relation = Trim(relation),
        Contact = contact,
        GuardianshipProof = Trim(guardianshipProof),
        RecordedAt = now,
        RecordedOn = today,
        RecordedBy = by,
        DueOn = today.AddDays(DaysToDecide),
    };

    public int DaysLeft(DateOnly today) => DueOn.DayNumber - today.DayNumber;

    /// <summary>Only before the due day: afterwards it is too late to say that it takes longer.</summary>
    public bool CanBeExtendedOn(DateOnly today) => today < DueOn;

    public void Extend(int days, string reason, bool tell, Guid? by, DateTimeOffset now)
    {
        DueOn = DueOn.AddDays(days);
        ExtensionDays = days;
        ExtensionReason = reason.Trim();
        ExtendedAt = now;
        ExtendedBy = by;
        ExtensionTelling = tell ? Telling.Waiting : Telling.No;
    }

    public void Approve(string? note, bool tell, Guid? by, DateTimeOffset now) => Decide(ErasureDecision.Approved, null, note, tell, by, now);

    public void Refuse(ErasureRefusal reason, string? note, bool tell, Guid? by, DateTimeOffset now) => Decide(ErasureDecision.Refused, reason, note, tell, by, now);

    public void Told(bool ofTheExtension, bool sent)
    {
        Telling telling = sent ? Telling.Sent : Telling.Failed;
        if (ofTheExtension)
        {
            ExtensionTelling = telling;
        }
        else
        {
            DecisionTelling = telling;
        }
    }

    private void Decide(ErasureDecision decision, ErasureRefusal? reason, string? note, bool tell, Guid? by, DateTimeOffset now)
    {
        Decision = decision;
        RefusalReason = reason;
        DecisionNote = Trim(note);
        DecidedAt = now;
        DecidedBy = by;
        DecisionTelling = tell ? Telling.Waiting : Telling.No;
        Contact = null;
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal enum ErasureMessageType : short
{
    Extended = 1,
    Refused = 2,
    Approved = 3,
}

/// <summary>What the person who asked is still to be told. It has the contact, which an erasure takes from the request, and goes once it was sent or
/// finally failed.</summary>
internal sealed class ErasureMessage
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid RequestId { get; init; }
    public ErasureMessageType Type { get; init; }
    public string Contact { get; init; } = string.Empty;
    public DateOnly RequestedOn { get; init; }
    public DateOnly? DueOn { get; init; }
    public ErasureRefusal? RefusalReason { get; init; }
    public string? ExtensionReason { get; init; }
    public bool MedicalKept { get; init; }
    public DateOnly? MedicalKeptUntil { get; init; }
    public DateOnly? BackupExpiresOn { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

internal enum HoldReason : short
{
    CourtCase = 1,
    Complaint = 2,
}

/// <summary>While it stands, nothing erases the student. One that was lifted stays on the bare id after an erasure, without its note.</summary>
internal sealed class ErasureHold
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid StudentId { get; init; }
    public HoldReason Reason { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset PlacedAt { get; init; }
    public Guid? PlacedBy { get; init; }
    public DateTimeOffset? LiftedAt { get; private set; }
    public Guid? LiftedBy { get; private set; }

    public void Lift(Guid? by, DateTimeOffset now)
    {
        LiftedAt = now;
        LiftedBy = by;
    }
}

/// <summary>When something was taken off the file of the student, or their rest was erased. Every other change is told by a row that is still there.</summary>
internal sealed class StudentFileChange
{
    public Guid StudentId { get; init; }
    public DateTimeOffset ChangedAt { get; init; }
}

/// <summary>That the list was looked at for this year: the Organization Administrators were told, or nobody was on it.</summary>
internal sealed class ErasureYearNotice
{
    public int Year { get; init; }
    public DateTimeOffset LookedAt { get; init; }
}
