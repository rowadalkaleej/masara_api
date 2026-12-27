using System.Globalization;
using Iep.Domain.Ieps;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>How far a student is on an objective, and whether its mastery rule is met. A result is written as "8", or as "4/5" for correct answers and
/// attempts, and each is of the day after the one before.</summary>
public sealed class ObjectiveProgressTests
{
    private const string NotStarted = nameof(IepObjectiveStatus.NotStarted);
    private const string InProgress = nameof(IepObjectiveStatus.InProgress);
    private const string RuleMet = nameof(IepObjectiveStatus.RuleMet);

    private static readonly DateOnly FirstDay = new(2030, 1, 15);

    /// <summary>From 4 to 10, to be reached three times in a row.</summary>
    private static readonly ProgressTerms Rating = new(LowerIsBetter: false, Baseline: 4, Target: 10, MinimumAttempts: null, MasterySessions: 3, MasteryConsecutive: true);

    private static readonly ProgressTerms Percent = Rating with { Baseline = 20, Target = 80, MinimumAttempts = 5 };

    [Theory]
    [InlineData("6 7 8", "50", 3)] // the example of the spec
    [InlineData("10 10 6 7 8", "50", 3)] // only the last three
    [InlineData("7", "50", 1)]
    [InlineData("6 7", "41.7", 2)]
    [InlineData("4 4 5", "5.6", 3)]
    [InlineData("1 2 3", "0", 3)]
    [InlineData("10", "100", 1)]
    [InlineData("", "0", 0)]
    public void Progress_IsTheWayFromTheBaselineToTheTarget_OfTheLastThree(string results, string percent, int basedOn)
    {
        var progress = ObjectiveProgress.Of(Rating, Results(results));

        Assert.Equal((percent, basedOn), (Shown(progress), progress.BasedOn));
    }

    [Theory]
    [InlineData("20", 0)]
    [InlineData("14 16 15", 50)]
    [InlineData("25", 0)]
    [InlineData("4", 100)]
    public void WhenLowerIsBetter_TheWayGoesDown(string results, int percent) =>
        Assert.Equal(percent, ObjectiveProgress.Of(Rating with { LowerIsBetter = true, Baseline = 20, Target = 10 }, Results(results)).Percent);

    [Theory]
    [InlineData(false, 8, 8, "8", 100)]
    [InlineData(false, 8, 8, "7", 0)]
    [InlineData(true, 8, 8, "8", 100)]
    [InlineData(true, 8, 8, "9", 0)]
    [InlineData(false, 9, 8, "10", 100)] // the student started past the target
    [InlineData(false, 9, 8, "7", 0)]
    [InlineData(true, 3, 5, "2", 100)]
    [InlineData(true, 3, 5, "6", 0)]
    public void WithoutAWayToGo_ItIsAllOrNothing(bool lowerIsBetter, int baseline, int target, string results, int percent) => Assert.Equal(
        percent, ObjectiveProgress.Of(Rating with { LowerIsBetter = lowerIsBetter, Baseline = baseline, Target = target }, Results(results)).Percent);

    [Fact]
    public void WithoutABaseline_ThereIsNoPercent_ButTheLatestResultAndTheStatus()
    {
        var progress = ObjectiveProgress.Of(Rating with { Baseline = null }, Results("10 10 10"));

        Assert.Null(progress.Percent);
        Assert.Equal((0, 10m, RuleMet), (progress.BasedOn, progress.Latest!.Value, progress.Status.ToString()));
    }

    [Fact]
    public void WithoutATarget_ThereIsNoPercent_AndTheRuleIsNeverMet()
    {
        var progress = ObjectiveProgress.Of(Rating with { Target = null }, Results("10 10 10"));

        Assert.Null(progress.Percent);
        Assert.Equal(InProgress, progress.Status.ToString());
    }

    [Theory]
    [InlineData("", NotStarted)]
    [InlineData("0", InProgress)]
    [InlineData("10 10", InProgress)]
    [InlineData("10 10 10", RuleMet)]
    [InlineData("1 10 10 10", RuleMet)]
    [InlineData("10 10 9 10", InProgress)]
    [InlineData("10 10 10 9", InProgress)] // the run is over
    public void InARow_TheRunEndsWithTheLatest(string results, string status) =>
        Assert.Equal(status, ObjectiveProgress.Of(Rating, Results(results)).Status.ToString());

    [Theory]
    [InlineData("10 1 10 1", InProgress)]
    [InlineData("10 1 10 1 10 1", RuleMet)]
    public void NotInARow_EachThatReachesTheTargetCounts(string results, string status) =>
        Assert.Equal(status, ObjectiveProgress.Of(Rating with { MasteryConsecutive = false }, Results(results)).Status.ToString());

    [Theory]
    [InlineData("5 5 5", RuleMet)]
    [InlineData("4 3 0", RuleMet)]
    [InlineData("5 5 6", InProgress)]
    public void WhenLowerIsBetter_TheTargetIsReachedAtOrBelowIt(string results, string status) =>
        Assert.Equal(status, ObjectiveProgress.Of(Rating with { LowerIsBetter = true, Target = 5, Baseline = 9 }, Results(results)).Status.ToString());

    [Theory]
    [InlineData("4/5 4/5 1/4 4/5", RuleMet, "100")] // it does not break the run
    [InlineData("4/5 4/5 4/4", InProgress, "100")] // nor does it count
    [InlineData("4/4", InProgress, "0")]
    [InlineData("0/5 5/5 5/5", InProgress, "77.8")]
    public void BelowTheMinimumOfAttempts_ASessionStartsTheObjective_AndIsLeftOutOfTheRest(string results, string status, string percent)
    {
        var progress = ObjectiveProgress.Of(Percent, Results(results));

        Assert.Equal((status, percent), (progress.Status.ToString(), Shown(progress)));
    }

    [Fact]
    public void TheLatestResult_IsTheRealOne_AlsoBelowTheMinimum_AndTheLatestThatCountsStandsBesideIt()
    {
        var progress = ObjectiveProgress.Of(Percent, Results("4/6 1/3"));

        Assert.Equal((33.33m, FirstDay.AddDays(1), true), (progress.Latest!.Shown, progress.Latest.HeldDate, progress.Latest.IsBelowMinimum));
        Assert.Equal((66.67m, FirstDay, 1), (progress.LatestCounted!.Shown, progress.LatestCounted.HeldDate, progress.Counted));
        Assert.Equal([false, true], progress.Points.Select(p => p.IsBelowMinimum));
    }

    /// <summary>A third that was rounded to 33.33 would stay below this target.</summary>
    [Fact]
    public void TheAverage_IsExact() =>
        Assert.Equal(100, ObjectiveProgress.Of(Percent with { Baseline = 0, Target = 33.333333m }, Results("2/6 2/6 2/6")).Percent);

    [Fact]
    public void TheOrder_IsByHeldDate_AndOnOneDayByNumber()
    {
        ObjectiveResult[] results = [Result(1, 3, 9), Result(0, 7, 10), Result(1, 2, 10), Result(0, 1, 10)];

        var progress = ObjectiveProgress.Of(Rating, results);

        Assert.Equal([10m, 10m, 10m, 9m], progress.Points.Select(p => p.Value));
        Assert.Equal(InProgress, progress.Status.ToString());

        static ObjectiveResult Result(int day, int number, int score) =>
            new(Guid.CreateVersion7(), FirstDay.AddDays(day), number, ResultValue.Blank with { Score = score });
    }

    /// <summary>Neither do they say anything about the result.</summary>
    [Fact]
    public void TheHelpGivenAndTheNote_ChangeNothing()
    {
        ObjectiveResult[] results = Results("4/5 4/5 3/5");

        var helped = ObjectiveProgress.Of(Percent, results.Select(r => r with { Value = r.Value with { Help = HelpGiven.Physical, Note = "نص" } }));

        var alone = ObjectiveProgress.Of(Percent, results);
        Assert.Equal((alone.Status, alone.Percent), (helped.Status, helped.Percent));
    }

    [Fact]
    public void AnAverage_CountsAMasteredOneInFull_ANotStartedOneAsNothing_AndLeavesOutAStoppedOneAndOneWithoutAPercent()
    {
        var average = ProgressAverage.Of(
        [
            (IepObjectiveStatus.Mastered, 40), (IepObjectiveStatus.NotStarted, null), (IepObjectiveStatus.InProgress, 50), (IepObjectiveStatus.RuleMet, 90),
            (IepObjectiveStatus.InProgress, null), (IepObjectiveStatus.Stopped, 70),
        ]);

        Assert.Equal(new ProgressAverage(60, 1, 5), average);
    }

    [Fact]
    public void WithoutAnObjectiveThatCounts_ThereIsNoAverage()
    {
        Assert.Equal(new ProgressAverage(null, 0, 0), ProgressAverage.Of([]));
        Assert.Equal(new ProgressAverage(null, 0, 0), ProgressAverage.Of([(IepObjectiveStatus.Stopped, 70)]));
        Assert.Equal(new ProgressAverage(null, 0, 1), ProgressAverage.Of([(IepObjectiveStatus.InProgress, null)]));
    }

    private static ObjectiveResult[] Results(string results) =>
        [.. results.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((r, i) => new ObjectiveResult(Guid.CreateVersion7(), FirstDay.AddDays(i), 1, Value(r)))];

    private static ResultValue Value(string result) => result.Split('/') is [var correct, var attempts]
        ? ResultValue.Blank with { Correct = Number(correct), Attempts = Number(attempts) }
        : ResultValue.Blank with { Score = Number(result) };

    private static string Shown(ObjectiveProgress progress) =>
        ObjectiveProgress.Shown(progress.Percent)!.Value.ToString("0.###", CultureInfo.InvariantCulture);

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
}
