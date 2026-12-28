using Iep.Domain.Ieps;

namespace Iep.Domain.Reports;

/// <summary>That an objective was mastered, or reopened. Every day here is in the branch.</summary>
/// <param name="Mastery">Which mastery it is, as <see cref="IepObjective.MasteryNumber"/>. Of a reopening, the one that it ended.</param>
/// <param name="Reason">Only of a mastery, when somebody gave one.</param>
internal sealed record MasteryTurn(bool IsMastered, int Mastery, DateTimeOffset At, DateOnly On, string? Reason);

/// <summary>That something about how an objective is measured became another one.</summary>
internal record Turn<T>(DateOnly On, T From, T To);

/// <summary>The same of the target or the baseline.</summary>
/// <param name="Reason">Of a target. Null for one that was changed before a reason was asked for.</param>
internal sealed record ValueTurn(DateOnly On, decimal? From, decimal? To, string? Reason = null) : Turn<decimal?>(On, From, To);

/// <summary>An objective with what happened to it, to tell how it stood on an earlier day. The objective itself keeps only how it stands now.</summary>
/// <param name="AddedOn">The day it came on the Active IEP, or a Supervisor approved it. Null when it was there from the start, or nobody knows.</param>
/// <param name="Masteries">The first one first, like the two after it.</param>
internal sealed record ObjectiveStory(
    IepObjective Objective, DateOnly? AddedOn, DateOnly? StoppedOn, IReadOnlyList<MasteryTurn> Masteries, IReadOnlyList<ValueTurn> Targets,
    IReadOnlyList<ValueTurn> Baselines)
{
    /// <summary>The day of the baseline. Null in it when nobody knows the day.</summary>
    public IReadOnlyList<Turn<DateOnly?>> BaselineDays { get; init; } = [];

    /// <summary>The minimum of attempts.</summary>
    public IReadOnlyList<Turn<int?>> Minimums { get; init; } = [];

    public IReadOnlyList<Turn<string?>> Directions { get; init; } = [];

    /// <summary>What a report says of it. Its status and how it is measured are those of the last day of the period, but for the unit, and only the sessions that
    /// were held by then count.</summary>
    /// <param name="results">Of the Complete sessions, in any order.</param>
    /// <param name="showsProgress">False when a Supervisor hides the progress: then only the name and the status are told.</param>
    /// <param name="startsAtBaseline">Of a Final report: the skill starts at its baseline, and not at a result.</param>
    /// <returns>Null when it was not on the IEP by then, or was stopped before the period.</returns>
    public ReportSkill? In(ReportPeriod period, IEnumerable<ObjectiveResult> results, bool showsProgress, string? comment, bool startsAtBaseline = false)
    {
        if (AddedOn > period.LastDay || StoppedOn < period.FirstDay)
        {
            return null;
        }

        MasteryTurn? last = LastTurnBy(period.LastDay);
        ProgressTerms terms = ProgressTerms.Of(Objective) with
        {
            Target = ValueOn(period.LastDay, Targets, Objective.Target),
            Baseline = ValueOn(period.LastDay, Baselines, Objective.Baseline),
            MinimumAttempts = ValueOn(period.LastDay, Minimums, Objective.MinimumAttempts),
            LowerIsBetter = ProgressTerms.IsLowerBetter(ValueOn(period.LastDay, Directions, Objective.Direction)),
            Reopening = last is { IsMastered: false } ? new Reopening(last.At, last.On) : null,
            Mastery = last is { IsMastered: true } ? last.Mastery : null,
        };
        var progress = ObjectiveProgress.Of(terms, results.Where(r => r.HeldDate <= period.LastDay));
        SkillStatus status = StoppedOn <= period.LastDay ? SkillStatus.Stopped
            : last is { IsMastered: true } ? SkillStatus.Mastered
            : progress.Status == IepObjectiveStatus.NotStarted ? SkillStatus.NotStarted
            : SkillStatus.InProgress;
        bool hasBegun = status is SkillStatus.Mastered or SkillStatus.InProgress;
        return new ReportSkill(
            Objective.Id, Objective.Performance, status, showsProgress ? ChangesIn(period) : null,
            showsProgress && hasBegun ? ProgressIn(period, status, terms, progress, startsAtBaseline) : null, comment);
    }

    /// <summary>Whether it was mastered in the period, and still was at its end.</summary>
    public bool WasMasteredIn(ReportPeriod period) =>
        !(StoppedOn <= period.LastDay) && LastTurnBy(period.LastDay) is { IsMastered: true } last && period.Holds(last.On);

    private MasteryTurn? LastTurnBy(DateOnly day) => Masteries.LastOrDefault(m => m.On <= day);

    private ReportProgress ProgressIn(ReportPeriod period, SkillStatus status, ProgressTerms terms, ObjectiveProgress progress, bool startsAtBaseline)
    {
        ReportResult? baseline = terms.Baseline is { } value ? new ReportResult(value, ValueOn(period.LastDay, BaselineDays, Objective.BaselineOn)) : null;
        ProgressPoint[] counted = [.. progress.Points.Where(p => !p.IsBelowMinimum)];
        ProgressPoint? start = startsAtBaseline ? null : counted.LastOrDefault(p => p.HeldDate < period.FirstDay) ?? counted.FirstOrDefault();
        var step = ProgressStep.Of(status == SkillStatus.Mastered ? IepObjectiveStatus.Mastered : IepObjectiveStatus.InProgress, progress.Percent);
        return new ReportProgress(
            step.Word, step.Steps, Objective.MeasurementType,
            Objective is { UnitAr: null, UnitEn: null } ? null : new BilingualText(Objective.UnitAr, Objective.UnitEn),
            terms.Direction, start is null ? baseline : ResultOf(start), progress.Latest is { } latest ? ResultOf(latest) : null, terms.Target, baseline,
            [.. progress.Points.Select(ResultOf)], CheckIn(period, status, progress));
    }

    /// <summary>A check that did not reach the target of a skill that is still Mastered is not told: neither word is true of it, and a Supervisor decides what
    /// follows.</summary>
    private static ReportCheck? CheckIn(ReportPeriod period, SkillStatus status, ObjectiveProgress progress) => status == SkillStatus.Mastered
        ? progress.IsHolding == true && period.Holds(progress.Check!.HeldDate) ? ReportCheck.Holding : null
        : progress.Checks.Any(c => period.Holds(c.HeldDate)) ? ReportCheck.WorkedOnAgain : null;

    private ReportChange[] ChangesIn(ReportPeriod period)
    {
        List<ReportChange> all =
        [
            .. Targets.Where(t => t.From != t.To).Select(t => new ReportChange(ReportChangeKind.TargetChanged, t.On, t.From, t.To, t.Reason)),
            .. Masteries.Select(m => new ReportChange(m.IsMastered ? ReportChangeKind.Mastered : ReportChangeKind.Reopened, m.On, null, null, m.Reason)),
        ];
        if (StoppedOn is { } stoppedOn)
        {
            all.Add(new ReportChange(ReportChangeKind.Stopped, stoppedOn, null, null, Objective.StopReason));
        }

        return [.. all.Where(c => period.Holds(c.On)).OrderBy(c => c.On)];
    }

    /// <summary>What the last change by then made of it, else what the first one after it took away, else what it is now.</summary>
    private static T ValueOn<T>(DateOnly day, IReadOnlyList<Turn<T>> turns, T now) =>
        turns.LastOrDefault(t => t.On <= day) is { } last ? last.To : turns.Count > 0 ? turns[0].From : now;

    private static ReportResult ResultOf(ProgressPoint point) => new(point.Shown, point.HeldDate);
}
