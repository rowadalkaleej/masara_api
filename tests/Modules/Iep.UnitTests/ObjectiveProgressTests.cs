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
    private static readonly DateTimeOffset Completed = new(2030, 1, 30, 9, 0, 0, TimeSpan.Zero);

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
            new(Guid.CreateVersion7(), FirstDay.AddDays(day), number, ResultValue.Blank with { Score = score }, Completed, Completed, CheckOfMastery: null);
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

    /// <summary>It was reopened at noon on the third day. Each session is written as its day, "m" or "e" for whether it was Complete in the morning or the evening
    /// of that third day, and its score.</summary>
    [Theory]
    [InlineData("", InProgress)]
    [InlineData("1m10 2m10", InProgress)] // what made it Mastered no longer counts
    [InlineData("1e10 2e10", InProgress)] // nor does a late entry for an earlier day
    [InlineData("3m10 3m10", InProgress)] // nor a session of that day that was Complete before
    [InlineData("3e10", InProgress)]
    [InlineData("3e10 4e10", RuleMet)]
    [InlineData("1m9 2e9 3e10 3e10", RuleMet)]
    [InlineData("3e10 4e10 5e9", InProgress)]
    public void AfterAReopening_OnlyTheSessionsSinceCountTowardTheRule(string sessions, string status)
    {
        DateTimeOffset noon = new(2030, 1, 17, 12, 0, 0, TimeSpan.Zero);
        ObjectiveResult[] results =
        [
            .. sessions.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((s, i) => new ObjectiveResult(
                Guid.CreateVersion7(), FirstDay.AddDays(Number(s[..1]) - 1), i, Value(s[2..]), noon.AddHours(s[1] == 'm' ? -1 : 1), noon.AddHours(s[1] == 'm' ? -1 : 1),
                CheckOfMastery: null)),
        ];

        var progress = ObjectiveProgress.Of(Rating with { MasterySessions = 2, Reopening = new Reopening(noon, FirstDay.AddDays(2)) }, results);

        Assert.Equal(status, progress.Status.ToString());

        // Everything else keeps all of them.
        var never = ObjectiveProgress.Of(Rating with { MasterySessions = 2 }, results);
        Assert.Equal((never.Percent, never.Counted, never.Latest), (progress.Percent, progress.Counted, progress.Latest));
        Assert.Equal(never.Points, progress.Points);
    }

    [Theory]
    [InlineData(4, "6 5 6 4 6", true)] // the example of the spec
    [InlineData(4, "6 5 6 4 7", false)]
    [InlineData(4, "6 5 6 4 7 7 6 5", false)] // the better one is among the last four
    [InlineData(4, "6 5 6 4 7 7 6 5 7", true)]
    [InlineData(4, "6 5 6 4", false)] // nothing came before the last four
    [InlineData(1, "6 6", true)]
    [InlineData(4, "", false)]
    public void WithoutImprovement_NoneOfTheLastResultsIsBetterThanTheBestBeforeThem(int sessions, string results, bool isWithout) =>
        Assert.Equal(isWithout, ObjectiveProgress.Of(Rating, Results(results)).IsWithoutImprovement(sessions, anew: null));

    [Theory]
    [InlineData("6 7 6 8 6", true)]
    [InlineData("6 7 6 8 5", false)]
    public void WhenLowerIsBetter_ALowerResultIsAnImprovement(string results, bool isWithout) => Assert.Equal(
        isWithout, ObjectiveProgress.Of(Rating with { LowerIsBetter = true, Baseline = 9, Target = 2 }, Results(results)).IsWithoutImprovement(4, anew: null));

    /// <summary>One right answer of one would be the best result for ever.</summary>
    [Theory]
    [InlineData("3/5 1/1 3/5", 1, true)]
    [InlineData("3/5 4/5 5/5 1/1", 2, false)]
    public void BelowTheMinimumOfAttempts_AResultIsNoImprovement_AndNoneOfTheLast(string results, int sessions, bool isWithout) =>
        Assert.Equal(isWithout, ObjectiveProgress.Of(Percent, Results(results)).IsWithoutImprovement(sessions, anew: null));

    /// <summary>Somebody dismissed or answered it at noon on the 20th. Each session is written as its day, "m" or "e" for whether it was signed in the morning or
    /// the evening of that day, or "l" for one that was entered late, on the 28th, and its score. None is better than the first.</summary>
    [Theory]
    [InlineData("15m6 16m5 17m6 18m4 19m6", false)]
    [InlineData("15m6 16m5 17m6 18m4 19m6 21e5 22e5 23e5", false)]
    [InlineData("15m6 16m5 17m6 18m4 19m6 21e5 22e5 23e5 24e5", true)]
    [InlineData("11l6 12l5 13l5 14l5 15m6 16m5 17m6 18m4 19m6", false)] // the last ones are those that were judged
    [InlineData("15m6 16m5 17m6 18m4 18l5 18l5 19l5 19l5 19m6", false)]
    [InlineData("15m6 16m5 17m6 18m4 19m6 19l5 21e5 22e5 23e5", false)] // three that were held since, and one before
    [InlineData("15m6 16m5 17m6 18m4 19m6 21l5 22l5 23l5 24l5", true)] // entered late, and held since
    [InlineData("15m6 16m5 17m6 18m4 20m6 21e5 22e5 23e5", false)] // on the same day, and before it
    [InlineData("15m6 16m5 17m6 18m4 20e6 21e5 22e5 23e5", true)]
    [InlineData("15m6 16m5 17m6 18m4 19m6 21e5 22e5 23e5 24e7", false)]
    public void OnceItWasDismissedOrAnswered_TheLastResultsMustAllBeOfSessionsHeldSince(string sessions, bool isWithout)
    {
        DateTimeOffset noon = new(2030, 1, 20, 12, 0, 0, TimeSpan.Zero);
        ObjectiveResult[] results =
        [
            .. sessions.Split(' ').Select((s, i) =>
            {
                DateOnly held = new(2030, 1, Number(s[..2]));
                DateTimeOffset signed = s[2] == 'l' ? noon.AddDays(8) : new(held.ToDateTime(new TimeOnly(s[2] == 'm' ? 9 : 18, 0)), TimeSpan.Zero);
                return new ObjectiveResult(Guid.CreateVersion7(), held, i, Value(s[3..]), signed, signed, CheckOfMastery: null);
            }),
        ];

        Assert.Equal(isWithout, ObjectiveProgress.Of(Rating, results).IsWithoutImprovement(4, new CountsAnew(noon, new DateOnly(2030, 1, 20))));
    }

    /// <summary>It was signed before the dismissal and Complete only after it, so it was held before.</summary>
    [Fact]
    public void ASessionThatWasOnlyCompletedAfterTheDismissal_WasHeldBeforeIt()
    {
        ObjectiveResult[] results = [.. Results("6 5").Select(r => r with { SignedAt = Completed.AddHours(-2), CompletedAt = Completed.AddHours(2) })];
        CountsAnew sameDay = new(Completed, FirstDay.AddDays(1));

        Assert.False(ObjectiveProgress.Of(Rating, results).IsWithoutImprovement(1, sameDay));
        Assert.True(ObjectiveProgress.Of(Rating, results).IsWithoutImprovement(1, sameDay with { At = Completed.AddHours(-3) }));
    }

    /// <summary>What the student could do before the skill was lost is no measure for how it comes back.</summary>
    [Fact]
    public void AfterAReopening_OnlyTheResultsSinceAreCompared()
    {
        ObjectiveResult[] results = [.. Results("10 10 4 5 6").Select((r, i) => i < 2 ? r : r with { CompletedAt = Completed.AddDays(2) })];
        ProgressTerms reopened = Rating with { Reopening = new Reopening(Completed.AddDays(1), FirstDay.AddDays(2)) };

        Assert.True(ObjectiveProgress.Of(Rating, results).IsWithoutImprovement(2, anew: null));
        Assert.False(ObjectiveProgress.Of(reopened, results).IsWithoutImprovement(2, anew: null));
    }

    [Theory]
    [InlineData(false, "10", true)]
    [InlineData(false, "9", false)]
    [InlineData(true, "10", true)]
    [InlineData(true, "11", false)]
    [InlineData(false, null, null)]
    public void AFollowUpCheck_HoldsWhenItReachesTheTarget_AndCountsInNothingElse(bool lowerIsBetter, string? check, bool? isHolding)
    {
        ObjectiveResult[] normal = Results("6 7 8");
        ProgressTerms terms = Rating with { LowerIsBetter = lowerIsBetter, Mastery = 2 };
        ObjectiveResult[] checks = check is null ? [] : [Check(check, day: 9, mastery: 2)];

        var progress = ObjectiveProgress.Of(terms, [.. normal, Check("1", day: 8, mastery: 1), .. checks]);

        Assert.Equal(isHolding, progress.IsHolding);
        Assert.Equal(1 + checks.Length, progress.Checks.Count);
        Assert.Equal(check is null ? null : FirstDay.AddDays(9), progress.Check?.HeldDate);
        var without = ObjectiveProgress.Of(terms, normal);
        Assert.Equal(
            (without.Percent, without.Counted, without.Latest, without.LatestCounted, without.Status),
            (progress.Percent, progress.Counted, progress.Latest, progress.LatestCounted, progress.Status));
        Assert.Equal(without.Points, progress.Points);
    }

    [Fact]
    public void AFollowUpCheckWithTooFewAttempts_OrWithoutATarget_SaysNeither()
    {
        Assert.Null(ObjectiveProgress.Of(Percent with { Mastery = 1 }, [Check("1/4", day: 9, mastery: 1)]).IsHolding);
        Assert.Null(ObjectiveProgress.Of(Rating with { Mastery = 1, Target = null }, [Check("10", day: 9, mastery: 1)]).IsHolding);
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("6", false, true)]
    [InlineData("", true, true)] // a check of an earlier mastery is all there is
    public void TheChart_HasSomethingToShow_AlsoWhenThatIsAFollowUpCheckOnly(string normal, bool hasCheck, bool hasResults) => Assert.Equal(
        hasResults, ObjectiveProgress.Of(Rating, [.. Results(normal), .. hasCheck ? [Check("7", day: 9, mastery: 1)] : Array.Empty<ObjectiveResult>()]).HasResults);

    /// <summary>Of a goal: M is Mastered, S Stopped, R Rule met and N Not started.</summary>
    [Theory]
    [InlineData("M", true)]
    [InlineData("M S M", true)]
    [InlineData("S S", false)]
    [InlineData("M R", false)]
    [InlineData("M N S", false)]
    [InlineData("", false)]
    public void AGoal_IsMastered_WhenEachObjectiveIsMasteredOrStopped_AndOneIsMastered(string objectives, bool isMastered) => Assert.Equal(
        isMastered,
        ProgressAverage.Of(objectives.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(o => (o switch
        {
            "M" => IepObjectiveStatus.Mastered,
            "S" => IepObjectiveStatus.Stopped,
            "R" => IepObjectiveStatus.RuleMet,
            _ => IepObjectiveStatus.NotStarted,
        }, (decimal?)null))).IsMastered);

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
        [.. results.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((r, i) => new ObjectiveResult(
            Guid.CreateVersion7(), FirstDay.AddDays(i), 1, Value(r), Completed, Completed, CheckOfMastery: null))];

    private static ObjectiveResult Check(string result, int day, int mastery) =>
        new(Guid.CreateVersion7(), FirstDay.AddDays(day), 1, Value(result), Completed, Completed, mastery);

    private static ResultValue Value(string result) => result.Split('/') is [var correct, var attempts]
        ? ResultValue.Blank with { Correct = Number(correct), Attempts = Number(attempts) }
        : ResultValue.Blank with { Score = Number(result) };

    private static string Shown(ObjectiveProgress progress) =>
        ObjectiveProgress.Shown(progress.Percent)!.Value.ToString("0.###", CultureInfo.InvariantCulture);

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
}
