using Diagnosis.Domain.MedicalDiagnoses;
using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>What someone decided for an item: the signer of its section proposes it, a Supervisor confirms it.</summary>
internal sealed record DecidedItem(Guid ItemId, DecisionKind Decision, int? Priority, string? Note, bool IsNoteInternal);

/// <summary>
/// The decision that whoever signed the section proposed for an item: always for a weak point, and for a strength when they
/// chose to. It never changes. Signing again makes new ones, and those before stay as history. The audit log says who
/// proposed something for which item and when, and leaves out what it is.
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

    [AuditIgnore]
    public DecisionKind Decision { get; private set; }

    /// <summary>1 comes first. Always there for a weak point.</summary>
    [AuditIgnore]
    public int? Priority { get; private set; }

    [AuditIgnore]
    public string? Note { get; private set; }

    /// <summary>The note is for the school only.</summary>
    public bool IsNoteInternal { get; private set; }
    public Guid ProposedBy { get; private set; }
    public DateTimeOffset ProposedAt { get; private set; }

    /// <summary>Null for the proposal of the last signature.</summary>
    public DateTimeOffset? ReplacedAt { get; private set; }

    public static ItemProposal Of(DecidedItem proposed, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SectionItemId = proposed.ItemId,
        Decision = proposed.Decision,
        Priority = proposed.Priority,
        Note = OptionalText.Clean(proposed.Note),
        IsNoteInternal = proposed.IsNoteInternal,
        ProposedBy = by,
        ProposedAt = now,
    };

    public void Replace(DateTimeOffset now) => ReplacedAt = now;
}
