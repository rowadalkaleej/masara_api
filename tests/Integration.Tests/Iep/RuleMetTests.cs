using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 98: who is told that the mastery rule of an objective is met, and until when that waits. Mohamed is responsible for the
/// objective, whose rule is one session at 10.</summary>
public sealed class RuleMetTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string RuleMetKey = "iep.rule_met";

    [Fact]
    public async Task TheSupervisorsAndWhoIsResponsible_AreTold_ButNotWhoCausedIt_AndNothingElseChanges()
    {
        using Recording r = await RecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await MeasureAsync(r, Looks, rule: (1, true));
        JsonElement before = await OnlyIepAsync(r.Huda, r.World.Student);

        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));
        await DrainOutboxAsync();

        foreach (HttpClient supervisor in new[] { r.Huda, reem })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, RuleMetKey));
            Assert.Equal(IepLink(r.Iep), Text(told, "link"));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain(Looks, told.GetRawText(), StringComparison.Ordinal);
        }

        JsonElement after = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal(("Active", Version(before)), (Text(after, "status"), Version(after)));

        // It is still met after the next session, so nobody is told again. By a session that Huda records, it is Mohamed who is told.
        await HoldEachAsync(r.Mohamed, r.Sessions[1..], Score(Own(r.Iep, Looks), 10), Score(Own(r.Iep, Looks), 9));
        await HoldEachAsync(r.Huda, r.Sessions[3..], Score(Own(r.Iep, Looks), 10));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(r.Mohamed, RuleMetKey));
        Assert.Single(await ToldAsync(r.Huda, RuleMetKey));
        await AssertWaitingAsync(reem, RuleMetKey, waiting: 1, handled: 1);
        foreach (HttpClient other in new[] { r.Rami, r.World.Omar, r.World.Ahmed, guardian })
        {
            Assert.Empty(await ToldAsync(other, RuleMetKey));
        }
    }

    [Fact]
    public async Task WhenItIsNoLongerMet_NobodyIsTold_AndWhatTheyWereToldIsHandled()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));
        await AssertHudaAsync(waiting: 1, handled: 0);

        // Another edit of the IEP leaves it waiting.
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "family-priorities", new { text = "النوم" }));
        await AssertHudaAsync(waiting: 1, handled: 0);

        await HoldEachAsync(r.Mohamed, r.Sessions[1..], Score(Own(r.Iep, Looks), 9));
        await AssertHudaAsync(waiting: 0, handled: 1);

        // Each time it gets there is told once. This time an edit takes it back, and then a stop.
        await HoldEachAsync(r.Mohamed, r.Sessions[2..], Score(Own(r.Iep, Looks), 10));
        await AssertHudaAsync(waiting: 1, handled: 1);
        await MeasureAsync(r, Looks, rule: (2, true));
        await AssertHudaAsync(waiting: 0, handled: 2);
        await ReadAsync(TryEditObjectiveAsync(r.Mohamed, r.Iep, Own(await OnlyIepAsync(r.Mohamed, r.World.Student), Looks), v => v["target"] = 9));
        await AssertHudaAsync(waiting: 1, handled: 2);
        await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        await AssertHudaAsync(waiting: 0, handled: 3);
        Assert.Empty(await ToldAsync(r.Mohamed, RuleMetKey));

        async Task AssertHudaAsync(int waiting, int handled)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(r.Huda, RuleMetKey, waiting, handled);
        }
    }

    [Fact]
    public async Task WhatIsNoLongerSoBeforeTheMessageGoesOut_IsNotTold_AndTheEndOfTheIepHandlesIt()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10), Score(Own(r.Iep, Looks), 9));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(r.Huda, RuleMetKey));

        await HoldEachAsync(r.Mohamed, r.Sessions[2..], Score(Own(r.Iep, Looks), 10));
        await DrainOutboxAsync();
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        await DrainOutboxAsync();

        await AssertWaitingAsync(r.Huda, RuleMetKey, waiting: 0, handled: 1);
        Assert.StartsWith("RuleMet", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);

        // It waits again once the IEP is reopened.
        await ReadAsync(TryReopenAsync(r.Huda, await OnlyIepAsync(r.Huda, r.World.Student), Today));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, RuleMetKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task ASessionWithoutAResult_OrNotHeld_DoesNotBreakARunInARow()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (2, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10), Percent(Own(r.Iep, Answers), 4, 5));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[2]));
        Assert.StartsWith("InProgress", await StandingAsync(r.Mohamed, r, Looks), StringComparison.Ordinal);

        await HoldEachAsync(r.Mohamed, r.Sessions[3..], Score(Own(r.Iep, Looks), 10));
        Assert.StartsWith("RuleMet", await StandingAsync(r.Mohamed, r, Looks), StringComparison.Ordinal);
    }

    /// <summary>Both are Complete at the end, and the second one sees what the first one did.</summary>
    [Fact]
    public async Task TwoSessionsThatAreSignedAtOnce_MeetTheRuleTogether_AndItIsToldOnce()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (2, true));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World,
            () => TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 10))),
            () => TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 10))));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        await DrainOutboxAsync();
        Assert.StartsWith("RuleMet", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);
        Assert.Single(await ToldAsync(r.Huda, RuleMetKey));
    }

    /// <summary>Mohamed left the care team, and Rami takes over. The Supervisors are asked for it also when the objective has begun.</summary>
    [Fact]
    public async Task AnObjectiveThatHasBegun_IsStillToBeGivenToSomebodyElse_WhenItsResponsiblePersonLeaves()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Says)));
        await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Answers)));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5));
        await RemoveMemberAsync(r.World.Layla, r.World.Student, r.World.MohamedId);
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, "iep.objectives_to_reassign", waiting: 1, handled: 0);

        await ReadAsync(TryGiveToAsync(r.Huda, r.Iep, Own(r.Iep, Looks), r.RamiId));
        await DrainOutboxAsync();

        await AssertWaitingAsync(r.Huda, "iep.objectives_to_reassign", waiting: 0, handled: 1);
    }
}
