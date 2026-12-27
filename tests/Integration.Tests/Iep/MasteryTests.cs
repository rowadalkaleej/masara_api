using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 99: a Supervisor confirms that an objective is Mastered, or reopens it, and nothing else changes that. Which sessions count after a
/// reopening is in the unit tests, case by case.</summary>
public sealed class MasteryTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string RuleMetKey = "iep.rule_met";
    private const string NoLongerMetKey = "iep.rule_no_longer_met";
    private const string ReassignKey = "iep.objectives_to_reassign";
    private const string ReasonNeeded = "iep.objectives.mastery_reason_needed";
    private const string ReadOnly = "iep.objectives.read_only";
    private const string Why = "يتقن المهارة في البيت.";

    /// <summary>28 days after <see cref="SessionTestBase.Today"/>, as the standard template says.</summary>
    private const string CheckOn = "2030-02-12";

    [Fact]
    public async Task WhatIsRuleMet_IsConfirmedWithoutAReason_AndTheOthersNeedOne_AndTheGoalFollowsByItself()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10), Percent(Own(r.Iep, Answers), 1, 5));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, RuleMetKey, waiting: 1, handled: 0);

        JsonElement iep = await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));

        JsonElement looks = Own(iep, Looks);
        JsonElement mastery = looks.GetProperty("mastery");
        Assert.Equal(("Mastered", "huda", null), (Text(looks, "status"), NameOf(mastery.GetProperty("by")), Text(mastery, "reason")));
        Assert.Equal((CheckOn, false), (Text(mastery.GetProperty("followUpCheck"), "checkOn"), Is(mastery.GetProperty("followUpCheck"), "isDue")));
        Assert.Equal((false, true, false, false, true),
            (Is(looks, "canEdit"), Is(looks, "canEditTarget"), Is(looks, "canStop"), Is(looks, "canMaster"), Is(looks, "canReopen")));
        Assert.Equal("Mastered -% of 0, 10", await StandingAsync(r.Mohamed, r, Looks));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, RuleMetKey, waiting: 0, handled: 1);

        // One is In progress and one Not started.
        foreach (string performance in new[] { Answers, Says })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, ReasonNeeded, TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, performance)));
            await AssertRefusedAsync(HttpStatusCode.Conflict, ReasonNeeded, TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, performance), " "));
            await AssertInvalidAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, performance), new string('a', 2001)), "reason");
            iep = await ReadAsync(TryMasterAsync(r.World.Layla, r.Iep, Own(r.Iep, performance), Why));
            Assert.Equal(("Mastered", Why), (Text(Own(iep, performance), "status"), Text(Own(iep, performance).GetProperty("mastery"), "reason")));
        }

        JsonElement line = (await HistoryAsync(r.Mohamed, iep))[0];
        Assert.Equal(("ObjectiveMastered", "layla"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("status", "NotStarted", "Mastered"), ("reason", null, Why), ("followUpCheckOn", null, CheckOn)], ChangesOf(line));
        Assert.StartsWith(Today, Text(line, "at"), StringComparison.Ordinal);

        // The audit log has who and when too. The reason can say something about the student.
        JsonElement[] audited = await AuditAsync(r.World.Ahmed, "IepObjective", Id(Own(iep, Says)));
        Assert.Contains(audited, a => Text(a, "action") == "Update"
            && a.GetProperty("newValues").TryGetProperty("MasteryReason", out JsonElement reason) && reason.GetString() == "***");

        // Shares is left. A Stopped one is not asked, and a Pending one is no part of the goal yet.
        Assert.Equal(("75%, 3 of 4 mastered", false), GoalIn(iep));
        iep = await PendingOfAsync(r.World, r.Rami, iep, "Waits");
        iep = await ReadAsync(TryStopAsync(r.Huda, iep, Own(iep, Shares)));
        Assert.Equal(("100%, 3 of 3 mastered", true), GoalIn(iep));
        iep = await ReadAsync(TryReopenObjectiveAsync(r.Huda, iep, Own(iep, Says)));
        Assert.False(GoalIn(iep).IsMastered);

        static (string Progress, bool IsMastered) GoalIn(JsonElement iep)
        {
            JsonElement goal = Assert.Single(Services(iep));
            return (AverageOf(goal.GetProperty("progress")), Is(goal, "isMastered"));
        }
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_DecideOnMastery_OnAnActiveIep()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        string url = $"objectives/{Id(Own(r.Iep, Looks))}";
        await AssertOnlySupervisorsAsync(
            r.World, r.Iep, (HttpMethod.Post, $"{url}/master", new { reason = Why }), (HttpMethod.Post, $"{url}/reopen", null),
            (HttpMethod.Post, $"{url}/stop", new { reason = Why }));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryMasterAsync(guardian, r.Iep, Own(r.Iep, Looks), Why));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryReopenObjectiveAsync(guardian, r.Iep, Own(r.Iep, Looks)));
        JsonElement read = Own(await OnlyIepAsync(r.Mohamed, r.World.Student), Looks);
        Assert.Equal((true, true, false, false), (Is(read, "canEdit"), Is(read, "canEditTarget"), Is(read, "canMaster"), Is(read, "canReopen")));

        // What is not Mastered is not reopened, and what is over is not mastered.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.not_mastered", TryReopenObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        JsonElement iep = await PendingOfAsync(r.World, r.Rami, r.Iep, "Waits");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.pending", TryMasterAsync(r.Huda, iep, Own(iep, "Waits"), Why));
        iep = await ReadAsync(TryStopAsync(r.Huda, iep, Own(iep, Shares)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryMasterAsync(r.Huda, iep, Own(iep, Shares), Why));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryReopenObjectiveAsync(r.Huda, iep, Own(iep, Shares)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryMasterAsync(r.Huda, iep, Own(iep, Looks), Why, Version(iep) + 1));

        // Of two who confirm it at once, the second finds that it is done.
        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryMasterAsync(r.Huda, iep, Own(iep, Looks), Why), () => TryMasterAsync(r.World.Layla, iep, Own(iep, Looks), Why));
        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, Task.FromResult(answers[1]));

        // Nothing may wait for a decision when the IEP is completed.
        await ReadAsync(TryRemoveAsync(r.Huda, iep, Own(iep, "Waits")));
        await ReadAsync(TryCompleteAsync(r.Huda, iep));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_open", TryReopenObjectiveAsync(r.Huda, iep, Own(iep, Looks)));
        read = Own(await OnlyIepAsync(r.Huda, r.World.Student), Looks);
        Assert.Equal((false, false), (Is(read, "canReopen"), Is(read, "canEditTarget")));
    }

    [Fact]
    public async Task AnObjectiveOfADraft_IsNotMastered()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        await AssertRefusedAsync(
            HttpStatusCode.Conflict, "iep.objectives.master_active_only", TryMasterAsync(w.Huda, iep, Own(iep, "Counts to ten"), Why));

        Assert.False(Is(Own(iep, "Counts to ten"), "canMaster"));
    }

    [Fact]
    public async Task AReopenedObjective_IsWorkedOnAgain_AndOnlyTheSessionsSinceMakeItRuleMet()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));
        await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        await MasterAsync(r, Says);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();

        JsonElement iep = await ReadAsync(TryReopenObjectiveAsync(huda, r.Iep, Own(r.Iep, Looks)));

        JsonElement looks = Own(iep, Looks);
        Assert.Equal((true, true, true, false), (IsNull(looks, "mastery"), Is(looks, "canEdit"), Is(looks, "canMaster"), Is(looks, "canReopen")));
        JsonElement line = (await HistoryAsync(mohamed, iep))[0];
        Assert.Equal(("ObjectiveReopened", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("status", "Mastered", "InProgress")], ChangesOf(line));
        Assert.Equal("InProgress 100% of 1, 10", await StandingAsync(mohamed, r, Looks));

        // It never goes back to Not started, also without any result.
        await ReadAsync(TryReopenObjectiveAsync(huda, iep, Own(iep, Says)));
        Assert.StartsWith("InProgress", await StandingAsync(mohamed, r, Says), StringComparison.Ordinal);

        // A late entry for the day before is on record, and does not count toward the rule.
        await HoldOnAsync(1, Today);
        Assert.Equal("InProgress 100% of 2, 10", await StandingAsync(mohamed, r, Looks));
        await HoldOnAsync(2, Wednesday);
        Assert.Equal("RuleMet 100% of 3, 10", await StandingAsync(mohamed, r, Looks));

        async Task HoldOnAsync(int session, string heldOn)
        {
            await ReadAsync(TryStartAsync(mohamed, r.Sessions[session]));
            await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[session], RecordOf(heldOn, 45, null, null, Score(Own(r.Iep, Looks), 10))));
        }
    }

    [Fact]
    public async Task WhoLeftWhileItWasMastered_IsToldOfAtTheReopening_Once_UntilSomebodyElseIsResponsible()
    {
        using Recording r = await RecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        foreach (string performance in new[] { Looks, Says, Answers })
        {
            await MasterAsync(r, performance);
        }

        await RemoveMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        await AssertReemAsync(waiting: 0, handled: 0);

        await ReadAsync(TryReopenObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        await AssertReemAsync(waiting: 1, handled: 0);
        Assert.Equal(IepLink(r.Iep), Text(Assert.Single(await ToldAsync(reem, ReassignKey)), "link"));

        // Another one of the same person says nothing new, and it waits for both.
        await ReadAsync(TryReopenObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Says)));
        await AssertReemAsync(waiting: 1, handled: 0);
        await ReadAsync(TryGiveToAsync(r.Huda, r.Iep, Own(r.Iep, Looks), r.RamiId));
        await AssertReemAsync(waiting: 1, handled: 0);
        await ReadAsync(TryGiveToAsync(r.Huda, r.Iep, Own(r.Iep, Says), r.RamiId));
        await AssertReemAsync(waiting: 0, handled: 1);

        // Then the next one is news again. Of an objective whose responsible person is there, nobody is told.
        await ReadAsync(TryReopenObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Answers)));
        await AssertReemAsync(waiting: 1, handled: 1);
        await ReadAsync(TryGiveToAsync(r.Huda, r.Iep, Own(r.Iep, Answers), r.RamiId));
        await MasterAsync(r, Shares);
        await ReadAsync(TryReopenObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Shares)));
        await AssertReemAsync(waiting: 0, handled: 2);

        async Task AssertReemAsync(int waiting, int handled)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(reem, ReassignKey, waiting, handled);
        }
    }

    /// <summary>They left and it was reopened before anybody was told of either.</summary>
    [Fact]
    public async Task WhenTheyLeftJustBeforeTheReopening_ItIsToldOnce()
    {
        using Recording r = await RecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        foreach (string performance in new[] { Looks, Says, Answers })
        {
            await MasterAsync(r, performance);
        }

        await DrainOutboxAsync();
        await RemoveMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        await ReadAsync(TryReopenObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        await DrainOutboxAsync();

        await AssertWaitingAsync(reem, ReassignKey, waiting: 1, handled: 0);
    }

    [Fact]
    public async Task WhenTheRuleIsNoLongerMet_ItStaysMastered_AndTheSupervisorsAreTold_UntilItIsMetAgainOrReopened()
    {
        using Recording r = await RecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));

        // Another session was recorded before the confirmation, and is signed after it.
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 9))));
        await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        await MasterAsync(r, Says);
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record()));

        await AssertToldAsync(hudas: (1, 0), reems: (1, 0));
        Assert.StartsWith("Mastered", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);
        JsonElement told = Assert.Single(await ToldAsync(r.Huda, NoLongerMetKey));
        Assert.Equal(IepLink(r.Iep), Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);

        // Who is responsible for it changes its target and its rule, and nothing else.
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        await AssertRefusedAsync(HttpStatusCode.Conflict, ReadOnly, TryEditObjectiveAsync(r.Mohamed, iep, Own(iep, Looks), v => (v["target"], v["priority"]) = (9, 5)));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.objectives.not_yours", TryEditObjectiveAsync(r.Rami, iep, Own(iep, Looks), v => v["target"] = 9));
        iep = await ReadAsync(TryEditObjectiveAsync(r.Mohamed, iep, Own(iep, Looks), v => v["target"] = 9));
        Assert.Equal(("Mastered", 9m), (Text(Own(iep, Looks), "status"), NumberOf(Own(iep, Looks), "target")));
        await AssertToldAsync(hudas: (0, 1), reems: (0, 1));

        // Not who caused it. The rule of Says was never met, so nothing breaks there.
        iep = await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Looks), v => v["target"] = 10));
        iep = await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Says), v => v["target"] = 20));
        Assert.Equal(("Mastered", "Mastered"), (Text(Own(iep, Looks), "status"), Text(Own(iep, Says), "status")));
        await AssertToldAsync(hudas: (0, 1), reems: (1, 1));

        await ReadAsync(TryReopenObjectiveAsync(r.Huda, iep, Own(iep, Looks)));
        await AssertToldAsync(hudas: (0, 1), reems: (0, 2));
        Assert.Empty(await ToldAsync(r.Mohamed, NoLongerMetKey));

        async Task AssertToldAsync((int Waiting, int Handled) hudas, (int Waiting, int Handled) reems)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(r.Huda, NoLongerMetKey, hudas.Waiting, hudas.Handled);
            await AssertWaitingAsync(reem, NoLongerMetKey, reems.Waiting, reems.Handled);
        }
    }

    [Fact]
    public async Task AnAcceptedChange_ThatBreaksTheRule_IsToldToo_AndItWaitsAgainAfterTheIepIsReopened()
    {
        using Recording r = await RecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));
        await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 9))));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, NoLongerMetKey));

        await ReadAsync(TryAcceptAsync(r.Huda, proposed, ChangesIn(proposed)[0]));

        Assert.StartsWith("Mastered", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, NoLongerMetKey, waiting: 1, handled: 0);
        Assert.Empty(await ToldAsync(r.Huda, NoLongerMetKey));

        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, NoLongerMetKey, waiting: 0, handled: 1);
        await ReadAsync(TryReopenAsync(r.Huda, await OnlyIepAsync(r.Huda, r.World.Student), Today));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, NoLongerMetKey, waiting: 1, handled: 1);
    }
}
