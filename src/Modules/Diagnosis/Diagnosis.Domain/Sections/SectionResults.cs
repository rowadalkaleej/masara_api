namespace Diagnosis.Domain.Sections;

internal sealed record ChecklistSectionPercentage(Guid ChecklistId, string Section, decimal? Percentage);

internal sealed record SkillAreaPercentage(Guid SkillAreaId, decimal? Percentage);

/// <summary>What is done about an item, proposed or confirmed. Stored by name.</summary>
internal enum DecisionKind
{
    AddToIep,
    Monitor,

    /// <summary>Never the default.</summary>
    NoAction,
}

/// <param name="Priority">The place of its skill area, 1 for the area with the lowest percentage.</param>
internal sealed record DefaultProposal(Guid SkillItemId, DecisionKind Decision, int Priority);

/// <summary>
/// What the answers of one diagnosis section come to. Calculated, not stored. An item above the student's age is never
/// a weak point and counts in no percentage. A percentage is exact, and null when there is nothing to count.
/// </summary>
/// <param name="WeakPoints">The skill items, in the order of the section.</param>
/// <param name="Strengths">The other items with an answer that counts: not those not assessed or above the student's age.</param>
/// <param name="ChecklistSections">In the order they first appear, as are the skill areas. An item of two checklists counts in
/// a section of each, and once in its skill area.</param>
/// <param name="DefaultProposals">For the weak points that came from a checklist, by priority.</param>
internal sealed record SectionResults(
    IReadOnlyList<Guid> WeakPoints,
    IReadOnlyList<Guid> Strengths,
    IReadOnlyList<ChecklistSectionPercentage> ChecklistSections,
    IReadOnlyList<SkillAreaPercentage> SkillAreas,
    IReadOnlyList<DefaultProposal> DefaultProposals)
{
    private const int SkillAreasAddedToIep = 3;

    /// <param name="items">The skill items of the section, in their order.</param>
    public static SectionResults Calculate(IReadOnlyList<SkillItem> items, int weakPointLine, int studentAgeInMonths)
    {
        ILookup<bool, SkillItem> answered = items.Where(i => !i.IsAbove(studentAgeInMonths) && i.Answer.Percentage is not null)
            .ToLookup(i => i.Answer.IsWeak(weakPointLine));
        SkillItem[] weak = [.. answered[true]];
        (SkillItem Item, decimal? Percentage)[] counts =
        [
            .. from item in items
               where item.SkillAreaId is not null
               select (item, item.IsAbove(studentAgeInMonths) ? null : item.Answer.Percentage),
        ];

        // Average leaves out the nulls, and is null when there is nothing else.
        SkillAreaPercentage[] skillAreas =
            [.. counts.GroupBy(c => c.Item.SkillAreaId!.Value, c => c.Percentage).Select(g => new SkillAreaPercentage(g.Key, g.Average()))];

        return new(
            [.. weak.Select(i => i.Id)],
            [.. answered[false].Select(i => i.Id)],
            [.. counts.SelectMany(c => c.Item.Checklists!, (c, place) => (Place: place, c.Percentage)).OrderBy(c => c.Place.Position)
                .GroupBy(c => (c.Place.ChecklistId, c.Place.Section), c => c.Percentage)
                .Select(g => new ChecklistSectionPercentage(g.Key.ChecklistId, g.Key.Section, g.Average()))],
            skillAreas,
            [.. Propose(weak, skillAreas)]);
    }

    private static IEnumerable<DefaultProposal> Propose(IReadOnlyList<SkillItem> weak, IReadOnlyList<SkillAreaPercentage> skillAreas) =>
        skillAreas
            .Where(a => a.Percentage is not null)
            .OrderBy(a => a.Percentage)
            .SelectMany((area, index) => weak
                .Where(i => i.SkillAreaId == area.SkillAreaId)
                .Select(i => new DefaultProposal(
                    i.Id, index < SkillAreasAddedToIep ? DecisionKind.AddToIep : DecisionKind.Monitor, index + 1)));
}
