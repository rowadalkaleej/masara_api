using SharedKernel;

namespace Iep.Domain.Ieps;

/// <param name="Participants">Who took part, as somebody wrote it: it can be a person from outside.</param>
/// <param name="Outcome">Null for none, like <paramref name="Notes"/>.</param>
internal sealed record ConsultationTerms(DateOnly HeldOn, string Participants, string Topic, string? Outcome, string? Notes);

/// <summary>An entry in the consultation log of an IEP (glossary: Consultation). It is for staff: the guardian never sees it.</summary>
internal sealed class IepConsultation : IAuditable
{
    public const int ParticipantsMaxLength = 500;
    public const int TopicMaxLength = 200;

    private IepConsultation()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public DateOnly HeldOn { get; private set; }

    [AuditIgnore]
    public string Participants { get; private set; } = string.Empty;

    [AuditIgnore]
    public string Topic { get; private set; } = string.Empty;

    [AuditIgnore]
    public string? Outcome { get; private set; }

    [AuditIgnore]
    public string? Notes { get; private set; }

    /// <summary>It stays the same when somebody else corrects the entry.</summary>
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>The last correction; null while there is none.</summary>
    public Guid? CorrectedBy { get; private set; }
    public DateTimeOffset? CorrectedAt { get; private set; }

    /// <summary>The one name of the entry: an IEP can have several.</summary>
    public IepValue Name => IepValue.Of(Topic)!;

    public ServiceValue[] Values =>
    [
        ServiceValue.Of("topic", Topic),
        ServiceValue.Of("heldOn", HeldOn),
        ServiceValue.Of("participants", Participants),
        ServiceValue.Of("outcome", Outcome),
        ServiceValue.Of("notes", Notes),
    ];

    public static IepConsultation Of(Guid iepId, ConsultationTerms terms, Guid by, DateTimeOffset now)
    {
        IepConsultation entry = new() { Id = Guid.CreateVersion7(), IepId = iepId, AddedBy = by, AddedAt = now };
        entry.Take(terms);
        return entry;
    }

    /// <returns>What changed: nothing when it is as it was.</returns>
    public IReadOnlyList<IepChange> Correct(ConsultationTerms terms, Guid by, DateTimeOffset now)
    {
        (ServiceValue[] before, IepValue name) = (Values, Name);
        Take(terms);
        IReadOnlyList<IepChange> changes = ServiceValue.Changed(before, Values, name);
        (CorrectedBy, CorrectedAt) = changes.Count > 0 ? (by, now) : (CorrectedBy, CorrectedAt);
        return changes;
    }

    private void Take(ConsultationTerms terms)
    {
        (HeldOn, Participants, Topic) = (terms.HeldOn, terms.Participants, terms.Topic);
        (Outcome, Notes) = (terms.Outcome, terms.Notes);
    }
}
