using Iep.Domain.Sessions;

namespace Iep.Domain.Ieps;

/// <summary>What the progress of an objective is measured by.</summary>
/// <param name="Baseline">Null when nobody knows it: then there is no percent.</param>
/// <param name="Target">Null for a quantity without one: then nothing reaches it.</param>
/// <param name="MinimumAttempts">Only of a percent: a session with fewer does not count.</param>
/// <param name="MasterySessions">With <paramref name="MasteryConsecutive"/>, the mastery rule.</param>
/// <param name="Reopening">The last one; null when it was never reopened.</param>
/// <param name="Mastery">Which of the times that it was mastered it stands in now; null when it is not Mastered.</param>
internal sealed record ProgressTerms(
    bool LowerIsBetter, decimal? Baseline, decimal? Target, int? MinimumAttempts, int MasterySessions, bool MasteryConsecutive, Reopening? Reopening = null,
    int? Mastery = null)
{
    // By their names in the catalog.
    private const string Higher = "HigherIsBetter";
    private const string Lower = "LowerIsBetter";

    /// <summary>Only a quantity has one of its own. The others go up.</summary>
    public string Direction => LowerIsBetter ? Lower : Higher;

    /// <param name="direction">As an objective has it: null for none of its own.</param>
    public static bool IsLowerBetter(string? direction) => direction == Lower;

    public static ProgressTerms Of(IepObjective o) =>
        new(
            IsLowerBetter(o.Direction), o.Baseline, o.Target, o.MinimumAttempts, o.MasterySessions, o.MasteryConsecutive,
            o is { ReopenedAt: { } at, ReopenedOn: { } on } ? new Reopening(at, on) : null, o.CurrentMastery);

    public bool Reaches(decimal value) => LowerIsBetter ? value <= Target : value >= Target;

    public decimal BestOf(IEnumerable<ProgressPoint> points) => LowerIsBetter ? points.Min(p => p.Value) : points.Max(p => p.Value);

    public bool IsBetter(decimal value, decimal than) => LowerIsBetter ? value < than : value > than;
}

/// <summary>That a Mastered objective was reopened.</summary>
/// <param name="On">The day in the branch.</param>
internal sealed record Reopening(DateTimeOffset At, DateOnly On)
{
    /// <summary>Whether the session counts toward the mastery rule since. A late entry for an earlier day does not, nor one that was Complete already.</summary>
    public bool IsBefore(ProgressPoint point) => point.HeldDate >= On && point.CompletedAt > At;
}

/// <summary>What a Complete session says about an objective. No other session has one of these.</summary>
/// <param name="Number">Of the session in its service.</param>
/// <param name="SignedAt">When it was signed, also while something was missing.</param>
/// <param name="CompletedAt">When the session became Complete.</param>
/// <param name="CheckOfMastery">As on <see cref="SessionResult"/>.</param>
internal sealed record ObjectiveResult(
    Guid SessionId, DateOnly HeldDate, int Number, ResultValue Value, DateTimeOffset SignedAt, DateTimeOffset CompletedAt, int? CheckOfMastery);

/// <summary>A result as a number in the measure of the objective.</summary>
/// <param name="Value">Exact.</param>
/// <param name="Shown">As the session shows it.</param>
/// <param name="IsBelowMinimum">It had too few attempts: it is shown, and counts neither toward mastery nor in the percent.</param>
internal sealed record ProgressPoint(
    Guid SessionId, DateOnly HeldDate, decimal Value, decimal Shown, bool IsBelowMinimum, DateTimeOffset SignedAt, DateTimeOffset CompletedAt);

/// <summary>
/// How far the student is on an objective (glossary: Progress), worked out from the results of its Complete sessions. This is the one calculation: every
/// figure and every status that follows from the sessions comes from here. What a Supervisor decided is not in it:
/// <see cref="IepObjective.Follow"/> keeps that.
/// </summary>
internal sealed class ObjectiveProgress
{
    /// <summary>The percent goes by the average of so many sessions, or of those that there are.</summary>
    private const int RecentSessions = 3;

    private readonly ProgressTerms terms;

    /// <summary>Those that count, since the objective was reopened when it was.</summary>
    private readonly ProgressPoint[] towardRule;

    private ObjectiveProgress(
        ProgressTerms terms, IReadOnlyList<ProgressPoint> points, IReadOnlyList<ProgressPoint> counted, ProgressPoint[] towardRule, decimal? percent)
    {
        (this.terms, this.towardRule) = (terms, towardRule);
        (Points, IsRuleMet, Percent) = (points, IsMet(terms, towardRule), percent);
        (Counted, LatestCounted) = (counted.Count, counted.Count > 0 ? counted[^1] : null);
    }

    /// <summary>Every result in the order in which the sessions were held, those below the minimum of attempts too. Not the follow-up checks.</summary>
    public IReadOnlyList<ProgressPoint> Points { get; }

    /// <summary>The follow-up checks in the same order, those of an earlier mastery too. Nothing but <see cref="Check"/> and <see cref="IsHolding"/> goes by
    /// them.</summary>
    public IReadOnlyList<ProgressPoint> Checks { get; private init; } = [];

    /// <summary>A Complete session has a result or a follow-up check of it, so its chart has something to show.</summary>
    public bool HasResults => Points.Count > 0 || Checks.Count > 0;

    /// <summary>The follow-up check of the mastery in which the objective stands now; null without one.</summary>
    public ProgressPoint? Check { get; private init; }

    /// <summary>Whether <see cref="Check"/> reaches the target. Null without one, and when it says neither: it had too few attempts, or there is no
    /// target.</summary>
    public bool? IsHolding { get; private init; }

    /// <summary>It was Mastered once, so it has begun, also without a result.</summary>
    private bool WasReopened { get; init; }

    /// <summary>The mastery rule holds now: over all the sessions, or over those since the objective was reopened.</summary>
    public bool IsRuleMet { get; }

    /// <summary>How much of the way from the baseline to the target is covered, from 0 to 100 and not rounded. Null without a baseline or a
    /// target.</summary>
    public decimal? Percent { get; }

    /// <summary>How many sessions count.</summary>
    public int Counted { get; }

    /// <summary>The real latest result, whether it counts or not.</summary>
    public ProgressPoint? Latest => Points.Count > 0 ? Points[^1] : null;

    public ProgressPoint? LatestCounted { get; }

    /// <summary>How many sessions the percent is worked out from; 0 without a percent.</summary>
    public int BasedOn => Percent is null ? 0 : Math.Min(Counted, RecentSessions);

    /// <summary>What the sessions say: Not started, In progress or Rule met.</summary>
    public IepObjectiveStatus Status =>
        Points.Count == 0 && !WasReopened ? IepObjectiveStatus.NotStarted : IsRuleMet ? IepObjectiveStatus.RuleMet : IepObjectiveStatus.InProgress;

    /// <summary>None of the last results is better than the best one before them (glossary: Needs review). Only results that count are compared, and after a
    /// reopening those since.</summary>
    /// <param name="sessions">How many of the last ones.</param>
    /// <param name="anew">Since when it counts anew: then the last ones all have to be of sessions held since. Null for from the beginning.</param>
    public bool IsWithoutImprovement(int sessions, CountsAnew? anew) =>
        towardRule.Length > sessions
            && (anew is null || towardRule.TakeLast(sessions).All(anew.IsBefore))
            && !terms.IsBetter(terms.BestOf(towardRule.TakeLast(sessions)), terms.BestOf(towardRule.SkipLast(sessions)));

    /// <param name="results">In any order.</param>
    public static ObjectiveProgress Of(ProgressTerms terms, IEnumerable<ObjectiveResult> results)
    {
        (int? CheckOf, ProgressPoint Point)[] all =
        [
            .. results.OrderBy(r => r.HeldDate).ThenBy(r => r.Number).ThenBy(r => r.SessionId).Select(r => (r.CheckOfMastery, new ProgressPoint(
                r.SessionId, r.HeldDate, r.Value.ToNumber(), r.Value.ToPercentage() ?? r.Value.ToNumber(), r.Value.Attempts < terms.MinimumAttempts,
                r.SignedAt, r.CompletedAt))),
        ];
        ProgressPoint[] points = [.. all.Where(r => r.CheckOf is null).Select(r => r.Point)];
        ProgressPoint[] counted = [.. points.Where(p => !p.IsBelowMinimum)];
        ProgressPoint[] towardRule = terms.Reopening is { } reopening ? [.. counted.Where(reopening.IsBefore)] : counted;
        ProgressPoint? check = terms.Mastery is { } mastery ? all.SingleOrDefault(r => r.CheckOf == mastery).Point : null;
        return new ObjectiveProgress(
            terms, points, counted, towardRule, PercentOf(terms, [.. counted.TakeLast(RecentSessions).Select(p => p.Value)]))
        {
            Checks = [.. all.Where(r => r.CheckOf is not null).Select(r => r.Point)],
            Check = check,
            IsHolding = check is null or { IsBelowMinimum: true } || terms.Target is null ? null : terms.Reaches(check.Value),
            WasReopened = terms.Reopening is not null,
        };
    }

    /// <summary>A percent as people read it. This is the one place where it is rounded.</summary>
    public static decimal? Shown(decimal? percent) => percent is { } exact ? decimal.Round(exact, 1, MidpointRounding.AwayFromZero) : null;

    /// <summary>In a row: the last sessions that count, so that a later one below the target ends the run.</summary>
    private static bool IsMet(ProgressTerms terms, ProgressPoint[] counted) =>
        (terms.MasteryConsecutive ? counted.TakeLast(terms.MasterySessions) : counted).Count(p => terms.Reaches(p.Value)) >= terms.MasterySessions;

    private static decimal? PercentOf(ProgressTerms terms, decimal[] recent)
    {
        if (terms is not { Baseline: { } baseline, Target: { } target })
        {
            return null;
        }

        if (recent.Length == 0)
        {
            return 0;
        }

        // Who started at the target or past it has no way to cover: the formula would divide by zero, or read a step back as progress.
        decimal average = recent.Average();
        return terms.Reaches(baseline) ? terms.Reaches(average) ? 100 : 0 : Math.Clamp(100 * (average - baseline) / (target - baseline), 0, 100);
    }
}

/// <summary>The progress of a goal, or of the whole IEP.</summary>
/// <param name="Percent">The average of its objectives, not rounded; null when none counts. One that has begun without a baseline or a target
/// has no percent and is left out, because it says nothing of how far the student is.</param>
/// <param name="Mastered">How many of <paramref name="Total"/> are Mastered.</param>
/// <param name="Total">How many objectives there are to master: all but the Stopped ones.</param>
internal sealed record ProgressAverage(decimal? Percent, int Mastered, int Total)
{
    /// <summary>All of them are Mastered or Stopped, and at least one is Mastered. This is the one place where a goal is mastered (glossary: Mastered).</summary>
    public bool IsMastered => Mastered > 0 && Mastered == Total;

    /// <param name="objectives">Where each stands, with its own percent. Without the Pending ones, which have no status.</param>
    public static ProgressAverage Of(IEnumerable<(IepObjectiveStatus Status, decimal? Percent)> objectives)
    {
        (IepObjectiveStatus Status, decimal? Percent)[] counting = [.. objectives.Where(o => o.Status != IepObjectiveStatus.Stopped)];
        return new ProgressAverage(
            counting.Average(o => o.Status switch
            {
                IepObjectiveStatus.Mastered => 100,
                IepObjectiveStatus.NotStarted => 0,
                _ => o.Percent,
            }),
            counting.Count(o => o.Status == IepObjectiveStatus.Mastered), counting.Length);
    }
}
