using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>Where an item of a diagnosis section is on one of the checklists of the section. An item of two checklists has a
/// place on each, and counts in the percentages of both.</summary>
internal sealed class SectionItemPlace : IAuditable
{
    private SectionItemPlace()
    {
    }

    /// <summary>The <see cref="SectionSkillItem"/>.</summary>
    public Guid SectionItemId { get; private set; }
    public Guid ChecklistId { get; private set; }
    public string SectionAr { get; private set; } = string.Empty;
    public string SectionEn { get; private set; } = string.Empty;

    /// <summary>Among the items of the diagnosis section. Those of a checklist added later are higher.</summary>
    public int Position { get; private set; }

    /// <summary>What tells the sections of one checklist apart: both names together. With the length of the first, two names
    /// never read like two others.</summary>
    public string SectionKey => $"{SectionAr.Length}:{SectionAr}{SectionEn}";

    public static SectionItemPlace On(Guid sectionItemId, Guid checklistId, string sectionAr, string sectionEn, int position) => new()
    {
        SectionItemId = sectionItemId,
        ChecklistId = checklistId,
        SectionAr = sectionAr,
        SectionEn = sectionEn,
        Position = position,
    };
}
