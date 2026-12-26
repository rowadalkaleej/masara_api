using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>A version of a checklist as the catalog has it when it is put on a section.</summary>
/// <param name="Items">In the order of the checklist.</param>
internal sealed record PickedChecklist(Guid Id, string NameAr, string NameEn, int VersionNumber, IReadOnlyList<PickedChecklistItem> Items);

internal sealed record PickedChecklistItem(string SectionAr, string SectionEn, PickedSkillItem Item);

/// <summary>
/// A checklist on a diagnosis section, in the version the diagnosis started with (glossary: Checklist). Its items are
/// ordinary items of the section, which hold their place on it. It is never taken off.
/// </summary>
internal sealed class SectionChecklist : IAuditable
{
    private SectionChecklist()
    {
    }

    public Guid Id { get; private set; }
    public Guid SectionId { get; private set; }
    public Guid ChecklistId { get; private set; }
    public string NameAr { get; private set; } = string.Empty;
    public string NameEn { get; private set; } = string.Empty;
    public int VersionNumber { get; private set; }
    public Guid AddedBy { get; private set; }
    public DateTimeOffset AddedAt { get; private set; }

    public static SectionChecklist Put(Guid sectionId, PickedChecklist checklist, Guid by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        SectionId = sectionId,
        ChecklistId = checklist.Id,
        NameAr = checklist.NameAr,
        NameEn = checklist.NameEn,
        VersionNumber = checklist.VersionNumber,
        AddedBy = by,
        AddedAt = now,
    };

    /// <summary>The same version for a section of a later diagnosis.</summary>
    public SectionChecklist CopyTo(Guid sectionId, Guid by, DateTimeOffset now) =>
        Put(sectionId, new PickedChecklist(ChecklistId, NameAr, NameEn, VersionNumber, []), by, now);
}
