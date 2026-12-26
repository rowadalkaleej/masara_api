using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>
/// The decision a Supervisor confirmed for an item when they approved the diagnosis. It stands beside what was proposed, which
/// stays as it is, and never changes. The audit log says who decided on which item and when, and leaves out what it is.
/// </summary>
internal sealed class ItemDecision : IAuditable
{
    private ItemDecision()
    {
    }

    /// <summary>The <see cref="SectionSkillItem"/>, which has one decision.</summary>
    public Guid SectionItemId { get; private set; }

    [AuditIgnore]
    public ProposedDecision Decision { get; private set; }

    /// <summary>1 comes first. Always there for a weak point something is done about.</summary>
    [AuditIgnore]
    public int? Priority { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>The note is for the school only.</summary>
    public bool IsNoteInternal { get; private set; }
    public Guid ConfirmedBy { get; private set; }
    public DateTimeOffset ConfirmedAt { get; private set; }

    public static ItemDecision Of(DecidedItem decided, Guid by, DateTimeOffset now) => new()
    {
        SectionItemId = decided.ItemId,
        Decision = decided.Decision,
        Priority = decided.Priority,
        Note = OptionalText.Clean(decided.Note),
        IsNoteInternal = decided.IsNoteInternal,
        ConfirmedBy = by,
        ConfirmedAt = now,
    };
}
