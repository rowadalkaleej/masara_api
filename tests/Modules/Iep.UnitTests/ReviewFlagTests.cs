using Iep.Domain.Ieps;
using Iep.Domain.Sessions;

namespace Iep.UnitTests;

/// <summary>When a flag is raised, clears and waits again (glossary: Needs review). Each step is a day later than the one before, at noon. A session is held on
/// its own day.</summary>
public sealed class ReviewFlagTests
{
    private static readonly DateTimeOffset Start = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IepObjective objective = IepObjective.Of(
        Guid.CreateVersion7(), Guid.CreateVersion7(),
        new PickedObjective(
            Guid.CreateVersion7(), new ObjectiveWords(new("ينظر", "Looks"), new(null, null), new(null, null)), MeasurementType.Rating, 10, null, null, 3, true, true, null,
            null, []), [], null, DateTimeOffset.UnixEpoch);

    private readonly List<ReviewFlag> flags = [];
    private readonly List<ObjectiveResult> results = [];
    private int day;
    private int? sessions = 4;
    private int? days;
    private int target = 8;

    /// <summary>The example of the review: the target is lowered as the answer, and with it the rule is met in the same save.</summary>
    [Fact]
    public void AnAnswerThatClearsTheFlag_CountsAfterItAsWell()
    {
        Hold(7, 6, 6, 6, 6);
        Assert.Equal("waits", Now());

        Answer(() => target = 6);
        Assert.Equal("none", Now());

        Hold(5);
        Assert.Equal("none", Now());
        Hold(5, 5);
        Assert.Equal("none", Now());
        Hold(5);
        Assert.Equal("waits", Now());
        Assert.Equal(2, flags.Count);
    }

    [Fact]
    public void AfterABetterResultThatIsCorrectedAway_TheAnswerStillCounts()
    {
        Hold(6, 5, 6, 4, 6);
        Answer();
        Hold(7);
        Assert.Equal("none", Now());

        Correct(5);
        Assert.Equal("none", Now());
        Hold(5, 5, 5);
        Assert.Equal("waits", Now());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterTheRuleWasOffAndOn_TheAnswerOrTheDismissalStillCounts(bool isDismissed)
    {
        Hold(6, 5, 6, 4, 6);
        Answer(isDismissal: isDismissed);
        Change(() => sessions = null);
        Assert.Equal("none", Now());

        Change(() => sessions = 4);
        Assert.Equal("none", Now());
        Hold(5, 5, 5);
        Assert.Equal("none", Now());
        Hold(5);
        Assert.Equal("waits", Now());
    }

    [Fact]
    public void AnAnsweredFlagThatWaitsAgain_WaitsNoMore_WhenTheRuleNoLongerHoldsSinceTheAnswer()
    {
        Hold(6, 5, 6, 4, 6);
        Answer();
        Hold(5, 5, 5, 5);
        Assert.Equal("waits", Now());
        DateTimeOffset raised = Assert.Single(flags).RaisedAt;

        // N is 5 for a while.
        Change(() => sessions = 5);
        Assert.Equal("answered", Now());
        Change(() => sessions = 4);
        Assert.Equal("waits", Now());

        // One of the four has no result any more.
        Correct(null);
        Assert.Equal("answered", Now());
        Hold(5);
        Assert.Equal("waits", Now());
        Assert.Equal((raised, false), (Assert.Single(flags).RaisedAt, flags[0].AnsweredAt is null));
    }

    [Fact]
    public void WithoutASession_AnAnsweredFlagWaitsNoMore_WhenMoreDaysAreAllowed()
    {
        (sessions, days) = (null, 21);
        Pass(21);
        Assert.Equal("waits", Now());
        Answer();
        Pass(21);
        Assert.Equal("waits", Now());

        Change(() => days = 30);
        Assert.Equal("answered", Now());
        Pass(9);
        Assert.Equal("waits", Now());
    }

    [Fact]
    public void WithoutAnAnswer_AFlagStaysAsItIs_UntilTheRuleNoLongerHolds()
    {
        Hold(6, 5, 6, 4, 6);
        DateTimeOffset raised = Assert.Single(flags).RaisedAt;
        Hold(6, 6);
        Assert.Equal(("waits", raised), (Now(), Assert.Single(flags).WaitsSince));

        Hold(7);
        Assert.Equal("none", Now());
    }

    // ---- what happens

    private DateTimeOffset Moment => Start.AddDays(day);

    private void Hold(params int[] scores)
    {
        foreach (int score in scores)
        {
            day++;
            results.Add(new ObjectiveResult(
                Guid.CreateVersion7(), DateOnly.FromDateTime(Moment.DateTime), day, ResultValue.Blank with { Score = score }, Moment, Moment, CheckOfMastery: null));
            Follow();
        }
    }

    /// <summary>The last session gets another score, or none.</summary>
    private void Correct(int? score)
    {
        ObjectiveResult last = results[^1];
        results.Remove(last);
        if (score is not null)
        {
            results.Add(last with { Value = ResultValue.Blank with { Score = score } });
        }

        Change(() => { });
    }

    private void Change(Action change)
    {
        day++;
        change();
        Follow();
    }

    private void Pass(int more)
    {
        for (int i = 0; i < more; i++)
        {
            Change(() => { });
        }
    }

    private void Answer(Action? with = null, bool isDismissal = false) => Change(() =>
    {
        with?.Invoke();
        ReviewFlag open = flags.Single(f => f.IsOpen);
        _ = isDismissal ? open.Dismiss(objective, "الوضع معروف.", Guid.NewGuid(), Moment) : open.Answer(objective, "نجرّب الصور.", Guid.NewGuid(), Moment);
    });

    private void Follow()
    {
        ProgressTerms terms = new(LowerIsBetter: false, Baseline: null, Target: target, MinimumAttempts: null, MasterySessions: 3, MasteryConsecutive: true);
        var progress = ObjectiveProgress.Of(terms, results);
        ReviewFlagKind kind = days is null ? ReviewFlagKind.NoImprovement : ReviewFlagKind.NoSession;
        ReviewRules rules = new(sessions, days, DateOnly.FromDateTime(Start.DateTime), NotBefore: null);
        var changed = ReviewFlag.Follow(
            objective.Id, kind, flags,
            since => progress.Status != IepObjectiveStatus.RuleMet && rules.Holds(
                kind, progress, null, since is { } at ? new CountsAnew(at, DateOnly.FromDateTime(at.DateTime)) : null, DateOnly.FromDateTime(Moment.DateTime)),
            Moment);
        if (changed is not null && !flags.Contains(changed))
        {
            flags.Add(changed);
        }
    }

    private string Now() => flags.SingleOrDefault(f => f.IsOpen) is not { } open ? "none" : open.IsWaiting ? "waits" : "answered";
}
