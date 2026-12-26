using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>Stored by name; the names are those of the catalog.</summary>
internal enum MeasurementType
{
    /// <summary>0 to 10, as in the diagnosis.</summary>
    Rating,
    Quantity,
    PercentCorrect,
}

/// <summary>An objective of the catalog as it is put on an IEP.</summary>
/// <param name="MasterySessions">With <paramref name="MasteryConsecutive"/>, its mastery rule.</param>
/// <param name="HasDefaultRule">The rule is the default one of the IEP: neither the objective nor a checklist gives it one.</param>
internal sealed record PickedObjective(
    Guid Id, BilingualText Performance, BilingualText Condition, BilingualText Criterion, MeasurementType MeasurementType, decimal? Target,
    int MasterySessions, bool MasteryConsecutive, bool HasDefaultRule, PickedEntry? Strategy, BilingualText? FamilyActivity);

/// <summary>An objective of an IEP (glossary: Objective), with the wording it had in the catalog when it was picked.</summary>
internal sealed class IepObjective : IAuditable
{
    private IepObjective()
    {
    }

    public Guid Id { get; private set; }
    public Guid IepId { get; private set; }
    public Guid GoalId { get; private set; }

    /// <summary>The entry of the catalog. An IEP has it once.</summary>
    public Guid CatalogObjectiveId { get; private set; }
    public string? PerformanceAr { get; private set; }
    public string? PerformanceEn { get; private set; }
    public string? ConditionAr { get; private set; }
    public string? ConditionEn { get; private set; }
    public string? CriterionAr { get; private set; }
    public string? CriterionEn { get; private set; }
    public MeasurementType MeasurementType { get; private set; }

    // Only of a quantity, from the first quantity it covers.
    public string? UnitAr { get; private set; }
    public string? UnitEn { get; private set; }
    public string? Direction { get; private set; }

    /// <summary>In the measure of the objective. Null when no point it covers has a score that can be read in it.</summary>
    [AuditIgnore]
    public decimal? Baseline { get; private set; }

    /// <summary>The day of the score, the last one when there are several.</summary>
    public DateOnly? BaselineOn { get; private set; }
    public decimal? Target { get; private set; }
    public int MasterySessions { get; private set; }
    public bool MasteryConsecutive { get; private set; }

    /// <summary>The mastery rule is the default one of the IEP.</summary>
    public bool HasDefaultRule { get; private set; }

    /// <summary>1 comes first.</summary>
    [AuditIgnore]
    public int? Priority { get; private set; }

    /// <summary>The user who works on it with the student; null while there is none.</summary>
    public Guid? ResponsibleId { get; private set; }
    public Guid? StrategyId { get; private set; }
    public string? StrategyCode { get; private set; }
    public string? StrategyNameAr { get; private set; }
    public string? StrategyNameEn { get; private set; }
    public string? FamilyActivityAr { get; private set; }
    public string? FamilyActivityEn { get; private set; }

    public PickedEntry? Strategy => StrategyId is { } id ? new PickedEntry(id, StrategyCode!, StrategyNameAr!, StrategyNameEn!) : null;

    /// <param name="covered">The most important first.</param>
    public static IepObjective Of(Guid iepId, PickedObjective objective, IReadOnlyList<IepPoint> covered, Guid? responsibleId)
    {
        IepPoint? quantity = objective.MeasurementType == MeasurementType.Quantity ? covered.FirstOrDefault(p => p.Type == PointType.Quantity) : null;
        (decimal? baseline, DateOnly? baselineOn) = BaselineOf(objective.MeasurementType, covered, quantity);
        return new IepObjective
        {
            Id = Guid.CreateVersion7(),
            IepId = iepId,
            GoalId = covered[0].GoalId,
            CatalogObjectiveId = objective.Id,
            PerformanceAr = objective.Performance.Ar,
            PerformanceEn = objective.Performance.En,
            ConditionAr = objective.Condition.Ar,
            ConditionEn = objective.Condition.En,
            CriterionAr = objective.Criterion.Ar,
            CriterionEn = objective.Criterion.En,
            MeasurementType = objective.MeasurementType,
            UnitAr = quantity?.UnitAr,
            UnitEn = quantity?.UnitEn,
            Direction = quantity?.Direction,
            Baseline = baseline,
            BaselineOn = baselineOn,
            Target = objective.Target ?? quantity?.Target,
            MasterySessions = objective.MasterySessions,
            MasteryConsecutive = objective.MasteryConsecutive,
            HasDefaultRule = objective.HasDefaultRule,
            Priority = covered.Min(p => p.Priority),
            ResponsibleId = responsibleId,
            StrategyId = objective.Strategy?.Id,
            StrategyCode = objective.Strategy?.Code,
            StrategyNameAr = objective.Strategy?.NameAr,
            StrategyNameEn = objective.Strategy?.NameEn,
            FamilyActivityAr = objective.FamilyActivity?.Ar,
            FamilyActivityEn = objective.FamilyActivity?.En,
        };
    }

    public void GoBy(int masterySessions, bool masteryConsecutive) =>
        (MasterySessions, MasteryConsecutive) = (masterySessions, masteryConsecutive);

    public void GiveTo(Guid responsibleId) => ResponsibleId = responsibleId;

    /// <summary>The average of the scores that can be read in the measure of the objective: for yes or no items, the share
    /// answered yes. A quantity is read only from those in the unit of <paramref name="quantity"/>, a rating or a percent only
    /// from ratings and yes or no items.</summary>
    private static (decimal? Score, DateOnly? On) BaselineOf(MeasurementType type, IReadOnlyList<IepPoint> covered, IepPoint? quantity)
    {
        IepPoint[] scored = [.. covered.Where(p => ScoreOf(p) is not null)];
        return scored.Length == 0 ? (null, null) : (decimal.Round(scored.Average(p => ScoreOf(p)!.Value), 2), scored.Max(p => p.ScoredOn));

        decimal? ScoreOf(IepPoint point) => type switch
        {
            MeasurementType.Quantity => point.UnitAr == quantity?.UnitAr && point.UnitEn == quantity?.UnitEn ? point.Value : null,
            MeasurementType.PercentCorrect => point.Percentage,
            _ => point.Percentage / 10,
        };
    }
}
