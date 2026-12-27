using System.Net;
using System.Text.Json;
using BuildingBlocks;
using Integration.Tests.Diagnosis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 98: what the Complete sessions say about an objective, a goal and the IEP. The cases of the calculation itself are unit tests. A
/// rating is reached at 10 and a percent at 80, three times in a row.</summary>
public sealed class IepProgressTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    [Fact]
    public async Task AnObjective_ShowsItsProgressBesideTheLatestResult_AndTheGoalAndTheIepTheirAverage()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 4);
        Assert.Equal("NotStarted 0% of 0, -", await StandingAsync(r.Huda, r, Looks));

        // Nobody knows where the student started with the words.
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6), Score(Own(r.Iep, Looks), 7), Score(Own(r.Iep, Looks), 8), Count(Own(r.Iep, Says), 3));

        Assert.Equal("InProgress 50% of 3, 8", await StandingAsync(r.Mohamed, r, Looks));
        Assert.Equal("InProgress -% of 0, 3", await StandingAsync(r.Mohamed, r, Says));
        JsonElement iep = await OnlyIepAsync(r.Mohamed, r.World.Student);
        Assert.Equal(Today, Text(Own(iep, Looks).GetProperty("progress").GetProperty("latest"), "date"));
        Assert.Equal("16.7%, 0 of 4 mastered", AverageOf(iep.GetProperty("progress")));
        Assert.Equal("16.7%, 0 of 4 mastered", AverageOf(Assert.Single(Services(iep)).GetProperty("progress")));

        // A Mastered one counts in full and a Stopped one not at all. A Pending one is no part of it yet.
        await MasterAsync(Own(iep, Says));
        await ReadAsync(TryStopAsync(r.Huda, iep, Own(iep, Shares)));
        iep = await PendingOfAsync(r.World, r.Rami, iep, "Waits");
        Assert.True(IsNull(Own(iep, "Waits"), "progress") && IsNull(Own(iep, "Waits"), "status"));
        Assert.Equal("50%, 1 of 3 mastered", AverageOf(iep.GetProperty("progress")));
        Assert.Equal("50%, 1 of 3 mastered", AverageOf(Assert.Single(Services(iep)).GetProperty("progress")));
    }

    [Fact]
    public async Task OnlyACompleteSessionWithAResult_Counts_AndAnUnfinishedOneNeverDoes_AndAfterTheEndTheFiguresStay()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 9))));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], RecordOf(Today, null, null, null, Score(Own(r.Iep, Looks), 9)), finishLater: true));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[2]));

        // In this one something else was worked on.
        await HoldEachAsync(r.Mohamed, r.Sessions[3..], Percent(Own(r.Iep, Answers), 4, 5));
        Assert.Equal("NotStarted 0% of 0, -", await StandingAsync(r.Mohamed, r, Looks));

        JsonElement completed = await ReadAsync(TryCompleteSessionAsync(r.Mohamed, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 5))));
        Assert.Equal("InProgress", Text(Card(completed, Looks), "status"));
        Assert.Equal("InProgress 50% of 1, 5", await StandingAsync(r.Mohamed, r, Looks));

        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        Assert.Equal("InProgress 50% of 1, 5", await StandingAsync(r.Mohamed, r, Looks));
    }

    [Fact]
    public async Task ASessionEnteredLate_LandsInItsPlaceByHeldDate()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0);
        MoveToDate(NextSunday, 10);
        using HttpClient mohamed = await MohamedAsync();
        foreach ((int session, string heldOn, int score) in new[] { (0, NextSunday, 10), (1, Thursday, 10), (2, Wednesday, 10) })
        {
            await HoldOnAsync(session, heldOn, score);
        }

        Assert.Equal("RuleMet 100% of 3, 10", await StandingAsync(mohamed, r, Looks));

        // Between two of these: it breaks the run, and the latest result stays the latest.
        await HoldOnAsync(3, "2030-01-18", 4);

        Assert.Equal("InProgress 80% of 3, 10", await StandingAsync(mohamed, r, Looks));

        async Task HoldOnAsync(int session, string heldOn, int score)
        {
            await ReadAsync(TryStartAsync(mohamed, r.Sessions[session]));
            await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[session], RecordOf(heldOn, 45, null, null, Score(Own(r.Iep, Looks), score))));
        }
    }

    [Fact]
    public async Task AProposedChange_CountsOnceItIsAccepted_AndOneOfASupervisorAtOnce()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0, rule: (1, true));
        JsonElement proposed = await ProposeAsync(r, 0, score: 10);
        Assert.Equal("InProgress 50% of 1, 5", await StandingAsync(r.Mohamed, r, Looks));

        JsonElement accepted = await ReadAsync(TryAcceptAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        Assert.Equal("RuleMet", Text(Card(accepted, Looks), "status"));
        Assert.Equal("RuleMet 100% of 1, 10", await StandingAsync(r.Mohamed, r, Looks));

        proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, proposed, Record(Score(Own(r.Iep, Looks), 1))));
        await ReadAsync(TryRejectAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        Assert.Equal("RuleMet 100% of 1, 10", await StandingAsync(r.Mohamed, r, Looks));

        await ReadAsync(TryChangeSessionAsync(r.Huda, proposed, Record(Score(Own(r.Iep, Looks), 9))));
        Assert.Equal("InProgress 90% of 1, 9", await StandingAsync(r.Mohamed, r, Looks));

        // Its only result is cleared, and another objective has one.
        await ReadAsync(TryChangeSessionAsync(r.Huda, proposed, Record(Blank(Own(r.Iep, Looks)), Percent(Own(r.Iep, Answers), 4, 5))));
        Assert.Equal("NotStarted 0% of 0, -", await StandingAsync(r.Mohamed, r, Looks));
        Assert.StartsWith("InProgress", await StandingAsync(r.Mohamed, r, Answers), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASessionBelowTheMinimumOfAttempts_IsTheLatestResult_AndCountsOnceTheMinimumIsLower()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Answers, baseline: 0, rule: (2, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Percent(Own(r.Iep, Answers), 5, 5, "Physical"), Percent(Own(r.Iep, Answers), 0, 4), Percent(Own(r.Iep, Answers), 8, 10));
        Assert.Equal("RuleMet 100% of 2, 80", await StandingAsync(r.Mohamed, r, Answers));
        await HoldEachAsync(r.Mohamed, r.Sessions[3..], Percent(Own(r.Iep, Answers), 1, 3));
        Assert.Equal("RuleMet 100% of 2, 33.33", await StandingAsync(r.Mohamed, r, Answers));

        await MeasureAsync(r, Answers, minimumAttempts: 4);

        Assert.Equal("InProgress 75% of 3, 33.33", await StandingAsync(r.Mohamed, r, Answers));
    }

    [Fact]
    public async Task AnotherTarget_Rule_Direction_OrBaseline_JudgesAllTheSessionsAnew_AndAnotherMemberIsRefused()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 4);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 8), Score(Own(r.Iep, Looks), 9), Score(Own(r.Iep, Looks), 7));
        Assert.Equal("InProgress 66.7% of 3, 7", await StandingAsync(r.Mohamed, r, Looks));

        // Who is responsible for it does this too.
        JsonElement iep = await ReadAsync(TryEditObjectiveAsync(r.Mohamed, r.Iep, Own(r.Iep, Looks), v => v["target"] = 7));
        Assert.Equal("RuleMet", Text(Own(iep, Looks), "status"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.objectives.not_yours", TryEditObjectiveAsync(r.Rami, iep, Own(iep, Looks), v => v["target"] = 5));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryCorrectBaselineAsync(r.Mohamed, iep, Own(iep, Looks), 1, Today));

        iep = await MeasureAsync(r, Looks, rule: (4, false));
        Assert.Equal("InProgress", Text(Own(iep, Looks), "status"));
        await MeasureAsync(r, Looks, target: 10, rule: (3, true));
        Assert.Equal("InProgress 71.4% of 3, 7", await CorrectedAsync(3));
        await AssertRefusedAsync(
            HttpStatusCode.Conflict, "iep.objectives.measure_in_use",
            TryEditObjectiveAsync(r.Huda, iep, Own(iep, Looks), v => (v["measurementType"], v["target"]) = ("PercentCorrect", 80)));

        // The direction of a quantity.
        await MeasureAsync(r, Says, baseline: 20, target: 5, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions[3..], Count(Own(r.Iep, Says), 4));
        Assert.Equal("InProgress 0% of 1, 4", await StandingAsync(r.Mohamed, r, Says));
        iep = await OnlyIepAsync(r.Huda, r.World.Student);
        await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Says), v => v["direction"] = "LowerIsBetter"));
        Assert.Equal("RuleMet 100% of 1, 4", await StandingAsync(r.Mohamed, r, Says));

        async Task<string> CorrectedAsync(decimal baseline)
        {
            await MeasureAsync(r, Looks, baseline: baseline);
            return await StandingAsync(r.Mohamed, r, Looks);
        }
    }

    [Fact]
    public async Task AnObjectiveThatIsWorkedOn_StaysSo_WhateverItsSessionsSay()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));
        JsonElement met = Own(await OnlyIepAsync(r.Mohamed, r.World.Student), Looks);
        Assert.Equal(("RuleMet", true), (Text(met, "status"), Is(met, "canEdit")));

        // It takes more results, and its responsible person still has it.
        await HoldEachAsync(r.Mohamed, r.Sessions[1..], Score(Own(r.Iep, Looks), 9));
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal("InProgress", Text(Own(iep, Looks), "status"));
        JsonElement mohamed = iep.GetProperty("careTeam").EnumerateArray().Single(m => Id(m.GetProperty("user")) == r.World.MohamedId);
        Assert.Equal(3, Number(mohamed, "responsibleFor"));

        // A Supervisor can stop it, and that stays when a session changes.
        await ReadAsync(TryStopAsync(r.Huda, iep, Own(iep, Looks)));
        await ReadAsync(TryChangeSessionAsync(r.Huda, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 10))));
        Assert.Equal("Stopped", Text(Own(await OnlyIepAsync(r.Huda, r.World.Student), Looks), "status"));
    }

    [Fact]
    public async Task ADraft_HasNoProgress()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        Assert.True(IsNull(iep, "progress") && IsNull(Own(iep, "Counts to ten"), "progress"));
        Assert.All(Services(iep), g => Assert.True(IsNull(g, "progress")));
    }

    [Fact]
    public async Task ReadingTheIep_TakesTheSameQueries_HoweverManyResultsThereAre()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await OnlyIepAsync(r.Huda, r.World.Student);
        using QueryCounter queries = new();
        await OnlyIepAsync(r.Huda, r.World.Student);
        int forOne = queries.Count;
        await HoldEachAsync(r.Mohamed, r.Sessions[1..], Score(Own(r.Iep, Looks), 7), Count(Own(r.Iep, Says), 3), Percent(Own(r.Iep, Answers), 4, 5));

        // Once before it counts: the check of her sign-in is cached for a few seconds only.
        await OnlyIepAsync(r.Huda, r.World.Student);
        queries.Reset();
        await OnlyIepAsync(r.Huda, r.World.Student);

        Assert.Equal(forOne, queries.Count);
    }

    /// <summary>The family can get a printed copy.</summary>
    [Fact]
    public async Task OnPaper_AnObjectiveWhoseRuleIsMet_IsInProgress()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));

        JsonElement print = await GetAsync(r.Huda, $"{IepUrl(Id(r.Iep))}/print");

        Assert.Equal("InProgress", Text(Own(print.GetProperty("iep"), Looks), "status"));
        Assert.DoesNotContain("RuleMet", print.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>What was there before the migration: every objective was Not started, whatever its sessions said. It goes by the same rules as the code.</summary>
    [Fact]
    public async Task TheObjectivesFromBefore_GetTheStatusThatTheirSessionsGiveThem_AndNobodyIsTold()
    {
        using Recording r = await RecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 12);
        await MeasureAsync(r, Looks, rule: (2, true));
        await MeasureAsync(r, Says, target: 5, rule: (2, false));
        await MeasureAsync(r, Answers, rule: (2, true));
        await HoldEachAsync(
            r.Mohamed, sessions,
            Score(Own(r.Iep, Looks), 10), Score(Own(r.Iep, Looks), 10), Score(Own(r.Iep, Looks), 9),
            Count(Own(r.Iep, Says), 6), Count(Own(r.Iep, Says), 1), Count(Own(r.Iep, Says), 5),
            Percent(Own(r.Iep, Answers), 1, 5), Percent(Own(r.Iep, Answers), 5, 5), Percent(Own(r.Iep, Answers), 0, 4), Percent(Own(r.Iep, Answers), 4, 5));
        string[] before = await StandingsAsync();
        Assert.Equal(["InProgress", "RuleMet", "RuleMet", "NotStarted"], before);
        await DrainOutboxAsync();
        long raised = await RaisedAsync("ObjectiveRuleMetChanged");

        // On the shared database, where the people are. Whatever happens, it ends with the schema of now.
        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            DbContext iep = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType)).Single(c => c.Model.GetDefaultSchema() == "iep");
            try
            {
                await iep.GetService<IMigrator>().MigrateAsync("20261227154946_ClassSchedules");
                Assert.Equal(4, await Factory.ScalarAsync<long>("select count(*) from iep.iep_objectives where \"Status\" = 'NotStarted'"));
            }
            finally
            {
                await iep.Database.MigrateAsync();
            }
        }

        Assert.Equal(before, await StandingsAsync());
        Assert.Equal(raised, await RaisedAsync("ObjectiveRuleMetChanged"));

        async Task<string[]> StandingsAsync()
        {
            JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
            return [.. new[] { Looks, Says, Answers, Shares }.Select(o => Text(Own(iep, o), "status")!)];
        }
    }
}
