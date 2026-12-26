using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>
/// The decision a Supervisor confirmed for an item when they approved the diagnosis. It stands beside what was proposed, which
/// stays as it is, and never changes. The audit log says who decided what and when, without the note.
/// </summary>
internal sealed class ItemDecision : IAuditable
{
    private ItemDecision()
    {
    }

    /// <summary>The <see cref="SectionSkillItem"/>, which has one decision.</summary>
    public Guid SectionItemId { get; private set; }

    /// <summary>The name of a <see cref="ProposedDecision"/>. A text, because the audit log shows an enum as a number.</summary>
    public string Decision { get; private set; } = string.Empty;

    /// <summary>1 comes first. Always there for a weak point something is done about.</summary>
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
        Decision = decided.Decision.ToString(),
        Priority = decided.Priority,
        Note = OptionalText.Clean(decided.Note),
        IsNoteInternal = decided.IsNoteInternal,
        ConfirmedBy = by,
        ConfirmedAt = now,
    };
}
