using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>What the signer of a section proposes for one of its items.</summary>
internal sealed record ProposedItem(Guid ItemId, ProposedDecision Decision, int? Priority, string? Note, bool IsNoteInternal);

/// <summary>
/// The decision that whoever signed the section proposed for an item: always for a weak point, and for a strength when they
/// chose to. It never changes. Signing again makes new ones, and those before stay as history. The audit log says who
/// proposed what and when, without the note.
/// </summary>
internal sealed class ItemProposal : IAuditable
{
    public const int LowestPriority = 1;
    public const int HighestPriority = 999;

    private ItemProposal()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The <see cref="SectionSkillItem"/>.</summary>
    public Guid SectionItemId { get; private set; }

    /// <summary>The name of a <see cref="ProposedDecision"/>. A text, because the audit log shows an enum as a number.</summary>
    public string Decision { get; private set; } = string.Empty;

    /// <summary>1 comes first. Always there for a weak point.</summary>
    public int? Priority { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>The note is for the school only.</summary>
    public bool IsNoteInternal { get; private set; }
    public Guid ProposedBy { get; private set; }
    public DateTimeOffset ProposedAt { get; private set; }

    /// <summary>Null for the proposal of the last signature.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public static ItemProposal Of(ProposedItem proposed, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SectionItemId = proposed.ItemId,
        Decision = proposed.Decision.ToString(),
        Priority = proposed.Priority,
        Note = OptionalText.Clean(proposed.Note),
        IsNoteInternal = proposed.IsNoteInternal,
        ProposedBy = by,
        ProposedAt = now,
    };

    public void Replace(DateTimeOffset now) => ReplacedAt = now;
}
