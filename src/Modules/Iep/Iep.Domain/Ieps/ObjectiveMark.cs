namespace Iep.Domain.Ieps;

/// <summary>What changed. Stored by name; all but the last are sent.</summary>
internal enum ObjectiveMarkKind
{
    Target,
    MasteryRule,
    Baseline,

    /// <summary>The objective is measured in another way since. What was marked before is in another measure, and is no longer shown.</summary>
    Measure,
}

/// <summary>That the target, the mastery rule or the baseline of an objective became another one while the IEP was Active, for its chart. The history of the
/// IEP has who did it and why, but names the objective by its wording only. It never changes. Not audited: the objective is.</summary>
internal sealed class ObjectiveMark
{
    private ObjectiveMark()
    {
    }

    public Guid Id { get; private set; }
    public Guid ObjectiveId { get; private set; }
    public ObjectiveMarkKind Kind { get; private set; }
    public DateTimeOffset At { get; private set; }

    /// <summary>The target or the baseline from then on. Null for no baseline, and of the other kinds.</summary>
    public decimal? Value { get; private set; }

    /// <summary>Only of a mastery rule, like <see cref="MasteryConsecutive"/>.</summary>
    public int? MasterySessions { get; private set; }
    public bool? MasteryConsecutive { get; private set; }

    /// <summary>One for each of the three that is another one now.</summary>
    /// <param name="before">In the measure that the objective still has.</param>
    public static IEnumerable<ObjectiveMark> Between(Guid objectiveId, ProgressTerms before, ProgressTerms after, DateTimeOffset now)
    {
        if (before.Target != after.Target)
        {
            yield return Of(objectiveId, ObjectiveMarkKind.Target, now, after.Target);
        }

        if ((before.MasterySessions, before.MasteryConsecutive) != (after.MasterySessions, after.MasteryConsecutive))
        {
            ObjectiveMark rule = Of(objectiveId, ObjectiveMarkKind.MasteryRule, now, null);
            (rule.MasterySessions, rule.MasteryConsecutive) = (after.MasterySessions, after.MasteryConsecutive);
            yield return rule;
        }

        if (before.Baseline != after.Baseline)
        {
            yield return Of(objectiveId, ObjectiveMarkKind.Baseline, now, after.Baseline);
        }
    }

    public static ObjectiveMark OfMeasure(Guid objectiveId, DateTimeOffset now) => Of(objectiveId, ObjectiveMarkKind.Measure, now, null);

    private static ObjectiveMark Of(Guid objectiveId, ObjectiveMarkKind kind, DateTimeOffset now, decimal? value) =>
        new() { Id = Guid.CreateVersion7(), ObjectiveId = objectiveId, Kind = kind, At = now, Value = value };
}
