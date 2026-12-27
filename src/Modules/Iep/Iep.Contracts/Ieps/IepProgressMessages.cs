using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

/// <summary>What was recorded last for an objective.</summary>
/// <param name="Value">In its measure: a score, a quantity, or the percentage of correct answers with at most two decimals.</param>
/// <param name="Date">The day on which the session was held.</param>
public sealed record IepLatestResult(decimal Value, DateOnly Date);

/// <summary>How far the student is on an objective, by the Complete sessions as they are now.</summary>
/// <param name="Percent">From 0 to 100, with one decimal at most: the way from the baseline to the target that the average of the last three sessions covers.
/// Null when the objective has no baseline or no target, and when it is Mastered.</param>
/// <param name="BasedOn">How many sessions the percent is worked out from: 0 to 3.</param>
/// <param name="Latest">The real latest result, also of a session with too few attempts, which counts in nothing else. Never a follow-up check. Null without
/// one.</param>
/// <param name="HasResults">The chart has something to show: a result, or a follow-up check, also of an earlier mastery. On paper it says only whether there is a
/// <paramref name="Latest"/> one.</param>
public sealed record IepObjectiveProgress(decimal? Percent, int BasedOn, IepLatestResult? Latest, bool HasResults);

/// <summary>The progress of a goal or of the IEP.</summary>
/// <param name="Percent">The average of its objectives, with one decimal at most. A Mastered one is 100, and one that is not started 0. One that
/// has begun and has no percent of its own is left out. Null when none is left.</param>
/// <param name="Mastered">The 3 of "3 of 5 objectives mastered".</param>
/// <param name="Of">The 5: all objectives but the Stopped and the Pending ones.</param>
public sealed record IepProgressAverage(decimal? Percent, int Mastered, int Of);

/// <summary>A result on the chart.</summary>
/// <param name="Value">As on <see cref="IepLatestResult"/>.</param>
/// <param name="BelowMinimum">The session had fewer attempts than the objective asks for, so it counts neither toward mastery nor in the percent.</param>
public sealed record IepChartPoint(Guid SessionId, DateOnly HeldDate, decimal Value, bool BelowMinimum);

/// <summary>That something about the objective became another one while the IEP was Active.</summary>
/// <param name="Date">In the branch of the student.</param>
/// <param name="What"><c>Target</c>, <c>MasteryRule</c> or <c>Baseline</c>.</param>
/// <param name="Value">What it was from then on. Null of a mastery rule, and of a baseline that was taken away.</param>
/// <param name="MasteryRule">The same of a mastery rule; null of the others.</param>
public sealed record IepChartChange(DateOnly Date, string What, decimal? Value, IepMasteryRule? MasteryRule);

/// <summary>What the chart of one objective is drawn from. It has no trend.</summary>
/// <param name="MeasurementType">As on <see cref="IepObjectiveItem"/>, like the unit. All numbers are in it.</param>
/// <param name="Direction"><c>HigherIsBetter</c> or <c>LowerIsBetter</c>, whatever the measurement type.</param>
/// <param name="Baseline">As it is now, like the target.</param>
/// <param name="Points">In the order in which the sessions were held.</param>
/// <param name="FollowUpChecks">The same for the follow-up checks, which are not among the points. Those of an earlier mastery stay, also once the objective
/// was reopened.</param>
/// <param name="Changes">The oldest first.</param>
public sealed record IepObjectiveChart(
    Guid ObjectiveId, string MeasurementType, IepText? Unit, string Direction, decimal? Baseline, decimal? Target, IReadOnlyList<IepChartPoint> Points,
    IReadOnlyList<IepChartPoint> FollowUpChecks, IReadOnlyList<IepChartChange> Changes);

/// <summary>For every reader of the IEP, in any status.</summary>
public sealed record GetObjectiveChartQuery(Guid Id, Guid ObjectiveId) : IQuery<IepObjectiveChart>;
