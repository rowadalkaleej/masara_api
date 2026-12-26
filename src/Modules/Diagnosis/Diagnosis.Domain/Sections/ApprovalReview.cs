using SharedKernel;

namespace Diagnosis.Domain.Sections;

/// <summary>An item a Supervisor decides on.</summary>
/// <param name="IsWeakPoint">Of the answer it has and the line in force now, whatever was proposed for it.</param>
/// <param name="IsStrength">The same. An item above the student's age is neither.</param>
internal sealed record ReviewedItem(SectionSkillItem Item, bool IsWeakPoint, bool IsStrength);

/// <summary>
/// What a Supervisor goes through before they approve a diagnosis: the items of its sections that have a proposal or are weak
/// points. It is worked out from the stored answers each time and never stored.
/// </summary>
internal sealed class ApprovalReview
{
    private readonly Dictionary<Guid, IReadOnlyList<ReviewedItem>> bySection;

    private ApprovalReview(Dictionary<Guid, IReadOnlyList<ReviewedItem>> bySection) => this.bySection = bySection;

    /// <summary>By priority, then those proposed without one, then the weak points nothing was proposed for: they came with a
    /// later change of the line.</summary>
    public IReadOnlyList<ReviewedItem> ItemsOf(DiagnosisSection section) => bySection[section.Id];

    public static ApprovalReview Of(IEnumerable<DiagnosisSection> sections, int weakPointLine, int studentAgeInMonths) =>
        new(sections.ToDictionary(s => s.Id, s => ToReview(s, weakPointLine, studentAgeInMonths)));

    private static IReadOnlyList<ReviewedItem> ToReview(DiagnosisSection section, int weakPointLine, int studentAgeInMonths)
    {
        SectionResults results = section.Results(weakPointLine, studentAgeInMonths);
        return
        [
            .. section.CurrentItems.Select(i => new ReviewedItem(i, results.WeakPoints.Contains(i.SkillItemId), results.Strengths.Contains(i.SkillItemId)))
                .Where(r => r.IsWeakPoint || r.Item.Proposal is not null)
                .OrderBy(r => r.Item.Proposal is null).ThenBy(r => r.Item.Proposal?.Priority ?? int.MaxValue),
        ];
    }

    /// <summary>Stores the decisions, one for each item and none for another. A strength is either added to the IEP or
    /// nothing is done about it, and nothing is done about an item that is neither a weak point nor a strength.</summary>
    public Result Confirm(IReadOnlyList<DecidedItem> decided, Guid by, DateTimeOffset now)
    {
        var items = bySection.Values.SelectMany(r => r).ToDictionary(r => r.Item.Id);
        if (decided.Count != items.Count || !items.Keys.ToHashSet().SetEquals(decided.Select(d => d.ItemId)))
        {
            return DiagnosisErrors.DecisionsIncomplete;
        }

        foreach (DecidedItem decision in decided)
        {
            if (decision.Decision == DecisionKind.NoAction)
            {
                continue;
            }

            ReviewedItem item = items[decision.ItemId];
            if (!item.IsWeakPoint && !(item.IsStrength && decision.Decision == DecisionKind.AddToIep))
            {
                return DiagnosisErrors.DecisionNotAllowed;
            }

            if (item.IsWeakPoint && decision.Priority is null)
            {
                return DiagnosisErrors.DecisionPriorityRequired;
            }
        }

        foreach (DecidedItem decision in decided)
        {
            items[decision.ItemId].Item.Confirm(decision, by, now);
        }

        return Result.Success();
    }
}
