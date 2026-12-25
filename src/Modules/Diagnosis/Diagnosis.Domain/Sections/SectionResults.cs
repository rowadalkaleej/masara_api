namespace Diagnosis.Domain.Sections;

internal sealed record ChecklistSectionPercentage(Guid ChecklistId, string Section, decimal? Percentage);

internal sealed record SkillAreaPercentage(Guid SkillAreaId, decimal? Percentage);

internal enum ProposedDecision
{
    AddToIep,
    Monitor,
}

/// <param name="Priority">The place of its skill area, 1 for the area with the lowest percentage.</param>
internal sealed record DefaultProposal(Guid SkillItemId, ProposedDecision Decision, int Priority);

/// <summary>
/// What the answers of one diagnosis section come to. Calculated, not stored. An item above the student's age is never
/// a weak point and counts in no percentage. A percentage is exact, and null when there is nothing to count.
/// </summary>
/// <param name="WeakPoints">The skill items, in the order of the section.</param>
/// <param name="ChecklistSections">In the order they first appear, as are the skill areas.</param>
/// <param name="DefaultProposals">For the weak points that came from a checklist, by priority.</param>
internal sealed record SectionResults(
    IReadOnlyList<Guid> WeakPoints,
    IReadOnlyList<ChecklistSectionPercentage> ChecklistSections,
    IReadOnlyList<SkillAreaPercentage> SkillAreas,
    IReadOnlyList<DefaultProposal> DefaultProposals)
{
    private const int SkillAreasAddedToIep = 3;

    /// <param name="items">The skill items of the section, in their order.</param>
    public static SectionResults Calculate(IReadOnlyList<SkillItem> items, int weakPointLine, int studentAgeInMonths)
    {
        SkillItem[] weak = [.. items.Where(i => !i.IsAbove(studentAgeInMonths) && i.Answer.IsWeak(weakPointLine))];
        (ChecklistPlace Place, decimal? Percentage)[] counts =
        [
            .. from item in items
               where item.Checklist is not null
               select (item.Checklist, item.IsAbove(studentAgeInMonths) ? null : item.Answer.Percentage),
        ];

        // Average leaves out the nulls, and is null when there is nothing else.
        SkillAreaPercentage[] skillAreas =
            [.. counts.GroupBy(c => c.Place.SkillAreaId, c => c.Percentage).Select(g => new SkillAreaPercentage(g.Key, g.Average()))];

        return new(
            [.. weak.Select(i => i.Id)],
            [.. counts.GroupBy(c => (c.Place.ChecklistId, c.Place.Section), c => c.Percentage)
                .Select(g => new ChecklistSectionPercentage(g.Key.ChecklistId, g.Key.Section, g.Average()))],
            skillAreas,
            [.. Propose(weak, skillAreas)]);
    }

    private static IEnumerable<DefaultProposal> Propose(IReadOnlyList<SkillItem> weak, IReadOnlyList<SkillAreaPercentage> skillAreas) =>
        skillAreas
            .Where(a => a.Percentage is not null)
            .OrderBy(a => a.Percentage)
            .SelectMany((area, index) => weak
                .Where(i => i.Checklist?.SkillAreaId == area.SkillAreaId)
                .Select(i => new DefaultProposal(
                    i.Id, index < SkillAreasAddedToIep ? ProposedDecision.AddToIep : ProposedDecision.Monitor, index + 1)));
}
