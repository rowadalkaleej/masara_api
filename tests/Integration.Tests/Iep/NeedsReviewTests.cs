using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks;
using BuildingBlocks.Jobs;
using Integration.Tests.Diagnosis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 100: an objective needs review when its results do not improve or it has no session for some time. Mohamed is responsible for Looks, a
/// rating with the target 10, and Rami for Shares. The IEP has N = 4 and D = 21 from the standard template, and here it runs until the end of March.</summary>
public sealed class NeedsReviewTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string Job = "iep.review-flags";
    private const string NoImprovementKey = "iep.no_improvement";
    private const string NoSessionKey = "iep.no_session";
    private const string Closed = "iep.review_flags.closed";
    private const string Note = "نجرّب بطاقات الصور.";

    /// <summary>21 days after <see cref="SessionTestBase.Today"/>.</summary>
    private const string DueDay = "2030-02-05";

    /// <summary>The example of the spec: the best so far is 6, and none of the four after it is better.</summary>
    private static readonly int[] Example = [6, 5, 6, 4, 6];

    private static readonly string[] AllOfIt = ["GoalsAndObjectives", "Progress"];

    [Fact]
    public async Task NoneOfTheLastFourIsBetter_RaisesAFlag_ThatIsToldOnce_ChangesNothing_AndClearsWithABetterResult()
    {
        using Recording r = await LongRecordingAsync();
        using HttpClient reem = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        JsonElement[] sessions = await SessionsAsync(r, 8);
        await HoldScoresAsync(r.Mohamed, r, sessions, Example[..4]);
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));
        JsonElement before = await OnlyIepAsync(r.Huda, r.World.Student);

        await HoldScoresAsync(r.Mohamed, r, sessions[4..], Example[4]);
        await DrainOutboxAsync();

        // Everybody who reads the IEP sees it.
        foreach (HttpClient reader in new[] { r.World.Layla, r.Huda, r.Mohamed, r.Rami, sara, coordinator, r.World.Ahmed })
        {
            Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(reader, r, Looks));
        }

        // It is Mohamed's session that raised it, and he is told too: the rule did it, and not he.
        foreach (HttpClient told in new[] { r.Huda, reem, r.Mohamed })
        {
            JsonElement message = Assert.Single(await ToldAsync(told, NoImprovementKey));
            Assert.Equal(IepLink(r.Iep), Text(message, "link"));
            Assert.DoesNotContain(Looks, message.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldAsync(r.Rami, NoImprovementKey));
        JsonElement after = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal(Version(before), Version(after));
        Assert.Equal(("InProgress", 10m, (3, true)), (Text(Own(after, Looks), "status"), NumberOf(Own(after, Looks), "target"), MasteryOf(Own(after, Looks))));

        // The family reads nothing of it, on their page or on paper.
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view", new { guardianSees = AllOfIt }));
        string mine = (await GetAsync(guardian, $"/api/v1/iep/my-children/{r.World.Student}/ieps")).GetRawText();
        Assert.All(["reviewFlag", "NoImprovement"], hidden => Assert.DoesNotContain(hidden, mine, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(await ToldAsync(guardian, NoImprovementKey));
        JsonElement printed = Own((await GetAsync(r.Huda, $"{IepUrl(Id(r.Iep))}/print")).GetProperty("iep"), Looks);
        Assert.Empty(printed.GetProperty("reviewFlags").EnumerateArray());

        // One more that is no better leaves it as it is, and a better one ends it.
        await HoldScoresAsync(r.Mohamed, r, sessions[5..], 6);
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 1, handled: 0);
        await HoldScoresAsync(r.Mohamed, r, sessions[6..], 7);
        await DrainOutboxAsync();
        Assert.Empty(await FlagsAsync(r.Mohamed, r, Looks));
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(r.Mohamed, NoImprovementKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task ACorrectedSession_RaisesAndClearsIt()
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 8);
        await HoldScoresAsync(r.Mohamed, r, sessions, 6, 5, 6, 4, 9);
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));

        await ReadAsync(TryChangeSessionAsync(r.Huda, sessions[4], Record(Score(Own(r.Iep, Looks), 6))));
        Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(r.Huda, r, Looks));

        await ReadAsync(TryChangeSessionAsync(r.Huda, sessions[4], Record(Score(Own(r.Iep, Looks), 8))));
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));
    }

    [Fact]
    public async Task WithoutASessionForTwentyOneDays_TheJobRaisesAFlagOnce_AndASessionClearsIt()
    {
        using Recording r = await LongRecordingAsync();
        await HoldScoresAsync(r.Mohamed, r, r.Sessions, 5);

        // Two days later Says has a session, and one more objective is approved.
        MoveToDate(Thursday, 10);
        using (HttpClient huda = await LaterAsync("huda"))
        using (HttpClient mohamed = await MohamedAsync())
        {
            await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
            await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], RecordOf(Thursday, 45, null, null, Count(Own(r.Iep, Says), 3))));
            JsonElement iep = await PendingAsync(mohamed, r, "Waves");
            await ReadAsync(TryApproveObjectiveAsync(huda, iep, Own(iep, "Waves")));
        }

        MoveToDate("2030-02-04", 10);
        await RunJobAsync(Job);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            Assert.All(await AllFlagsAsync(huda, r), f => Assert.Empty(f.Flags));
        }

        // Answers and Shares never had a session: their days count from the day on which the IEP became Active.
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        await RunJobAsync(Job);
        using HttpClient later = await LaterAsync("huda");
        using HttpClient responsible = await MohamedAsync();
        using HttpClient rami = await LaterAsync("rami");
        Assert.Equal([Answers, Looks, Shares], await FlaggedAsync(later, r));
        Assert.Equal([$"NoSession since {DueDay}"], await FlagsAsync(later, r, Shares));
        await AssertWaitingAsync(later, NoSessionKey, waiting: 3, handled: 0);
        await AssertWaitingAsync(responsible, NoSessionKey, waiting: 2, handled: 0);
        await AssertWaitingAsync(rami, NoSessionKey, waiting: 1, handled: 0);

        await ReadAsync(TryStartAsync(responsible, r.Sessions[2]));
        await ReadAsync(TrySignSessionAsync(responsible, r.Sessions[2], RecordOf(DueDay, 45, null, null, Score(Own(r.Iep, Looks), 5))));
        await DrainOutboxAsync();
        Assert.Equal([Answers, Shares], await FlaggedAsync(later, r));
        await AssertWaitingAsync(later, NoSessionKey, waiting: 2, handled: 1);

        // The others count from their session, and from the day on which the objective was approved.
        MoveToDate("2030-02-07", 10);
        await RunJobAsync(Job);
        using HttpClient last = await LaterAsync("huda");
        Assert.Equal([Answers, Says, Shares, "Waves"], await FlaggedAsync(last, r));
    }

    /// <summary>Both found the same objectives before either had the lock.</summary>
    [Fact]
    public async Task TwoHostsAtOnce_TellOnce_AndTheDatabaseKeepsOneOpenFlagOfEachRule()
    {
        using Recording r = await LongRecordingAsync();
        MoveToDate(DueDay, 10);

        await InTurnAsync(r.World, JobAsync, JobAsync);
        await DrainOutboxAsync();

        using HttpClient huda = await LaterAsync("huda");
        Assert.Equal([Answers, Looks, Says, Shares], await FlaggedAsync(huda, r));
        await AssertWaitingAsync(huda, NoSessionKey, waiting: 4, handled: 0);
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            """
            insert into iep.iep_review_flags ("Id", "ObjectiveId", "Kind", "RaisedAt") select gen_random_uuid(), "ObjectiveId", "Kind", now() from iep.iep_review_flags
            """));
        Assert.Equal("ux_iep_review_flags_one_open", refused.ConstraintName);

        async Task<HttpResponseMessage> JobAsync()
        {
            await using AsyncServiceScope host = Factory.Services.CreateAsyncScope();
            await host.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == Job).RunAsync(CancellationToken.None);
            return new HttpResponseMessage();
        }
    }

    [Fact]
    public async Task ASupervisorChangesTheTwoNumbersOnOneIep_AndEachRuleGoesByItsOwn()
    {
        using Recording r = await LongRecordingAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal((4, 21), NumbersOf(iep));
        foreach (HttpClient reader in new[] { r.Mohamed, sara })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryNumbersAsync(reader, iep, 2, 2));
        }

        await HoldScoresAsync(r.Mohamed, r, await SessionsAsync(r, 8), Example);
        Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(r.Huda, r, Looks));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 1, handled: 0);

        // Without N the first rule is off, and the second one is not.
        await ReadAsync(TryNumbersAsync(r.Huda, iep, null, 21));
        await DrainOutboxAsync();
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 0, handled: 1);
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using HttpClient layla = await Factory.SignInAsync("layla@masara.test", NewPassword);
        Assert.Equal([$"NoSession since {DueDay}"], await FlagsAsync(layla, r, Looks));

        // Without D it is the other way around. The change is followed at once.
        await ReadAsync(TryNumbersAsync(layla, iep, 4, null));
        await RunJobAsync(Job);
        Assert.Equal([$"NoImprovement since {DueDay}"], await FlagsAsync(layla, r, Looks));
        Assert.Empty(await FlagsAsync(layla, r, Shares));
        await ReadAsync(TryNumbersAsync(layla, iep, 5, null));
        Assert.Empty(await FlagsAsync(layla, r, Looks));

        JsonElement line = (await HistoryAsync(layla, iep)).First(h => Text(h, "kind") == "SettingsChanged");
        Assert.Equal([("sessionsWithoutImprovement", "4", "5")], ChangesOf(line));
        Assert.Equal(await Factory.UserIdAsync("layla@masara.test"), Id(line.GetProperty("by")));
    }

    [Fact]
    public async Task ARuleMetAMasteredAndAStoppedObjective_AreNeverFlagged()
    {
        using Recording r = await LongRecordingAsync();
        await ReadAsync(TryNumbersAsync(r.Huda, r.Iep, 1, 21));
        await HoldScoresAsync(r.Mohamed, r, r.Sessions, 10, 10);
        Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(r.Huda, r, Looks));

        await HoldScoresAsync(r.Mohamed, r, r.Sessions[2..], 10);
        Assert.StartsWith("RuleMet", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));

        await MasterAsync(r, Says);
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using HttpClient huda = await LaterAsync("huda");
        Assert.Equal([Answers, Shares], await FlaggedAsync(huda, r));
        await ReadAsync(TryStopAsync(huda, r.Iep, Own(r.Iep, Shares)));
        await RunJobAsync(Job);
        Assert.Equal([Answers], await FlaggedAsync(huda, r));
        await AssertWaitingAsync(huda, NoSessionKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task TheResponsibleMemberAndASupervisor_AnswerAFlag_WithANoteOrAnotherTarget_AndTheAnswerIsKept()
    {
        using Recording r = await LongRecordingAsync();
        await HoldScoresAsync(r.Mohamed, r, await SessionsAsync(r, 8), Example);
        await DrainOutboxAsync();
        JsonElement flag = await FlagAsync(r.Huda, r, Looks);
        await AssertOnlyWhoMayAsync(r, flag, "answer");
        await AssertInvalidAsync(TryAsync(r.Mohamed, r, flag, "answer", " "), "note");

        JsonElement iep = await ReadAsync(TryAsync(r.Mohamed, r, flag, "answer", Note));

        // It stays with the objective until it clears or is dismissed. Nobody has to answer it any more.
        JsonElement answer = Assert.Single(Own(iep, Looks).GetProperty("reviewFlags").EnumerateArray()).GetProperty("answer");
        Assert.Equal((Note, r.World.MohamedId), (Text(answer, "note"), Id(answer.GetProperty("by"))));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 0, handled: 1);
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("ReviewFlagAnswered", Text(line, "kind"));
        Assert.Equal([("reviewFlag", null, "NoImprovement"), ("note", null, Note)], ChangesOf(line));

        // With the form of the objective, when it changes the target or the rule.
        await AssertRefusedAsync(
            HttpStatusCode.BadRequest, "iep.review_flags.answer_changes_nothing", TryEditAsync(r.Huda, r, flag, v => v["priority"] = 2));
        iep = await ReadAsync(TryEditAsync(r.Huda, r, flag, v => v["target"] = 8));
        answer = Assert.Single(Own(iep, Looks).GetProperty("reviewFlags").EnumerateArray()).GetProperty("answer");
        Assert.Equal((true, await HudaIdAsync()), (IsNull(answer, "note"), Id(answer.GetProperty("by"))));
        line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("ObjectiveChanged", Text(line, "kind"));
        Assert.Contains(("target", "10", "8"), ChangesOf(line));
        Assert.Contains(("reason", null, TargetReason), ChangesOf(line));
        Assert.Contains(("reviewFlag", null, "NoImprovement"), ChangesOf(line));
        await ReadAsync(TryEditAsync(r.Mohamed, r, flag, v => v["masteryRule"] = new JsonObject { ["sessions"] = 2, ["consecutive"] = false }));

        // None of it lets Mohamed stop the objective.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryStopAsync(r.Mohamed, r.Iep, Own(r.Iep, Looks)));

        JsonElement[] audited = await AuditAsync(r.World.Ahmed, "ReviewFlag");
        Assert.Contains(audited, a => Text(a, "userEmail") == ApiFactory.Mohamed && Text(a, "action") == "Update");
        Assert.DoesNotContain(Note, string.Concat(audited.Select(a => a.GetRawText())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADismissalNeedsANote_AndTheFlagReturnsOnlyAfterFourMoreSessionsWithoutImprovement()
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 12);
        await HoldScoresAsync(r.Mohamed, r, sessions, Example);
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 1, handled: 0);
        JsonElement flag = await FlagAsync(r.Huda, r, Looks);
        await AssertOnlyWhoMayAsync(r, flag, "dismiss");
        await AssertInvalidAsync(TryAsync(r.Mohamed, r, flag, "dismiss", null), "note");

        JsonElement iep = await ReadAsync(TryAsync(r.Mohamed, r, flag, "dismiss", Note));

        Assert.Empty(Own(iep, Looks).GetProperty("reviewFlags").EnumerateArray());
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 0, handled: 1);
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal(("ReviewFlagDismissed", r.World.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("reviewFlag", null, "NoImprovement"), ("note", null, Note)], ChangesOf(line));

        await HoldScoresAsync(r.Mohamed, r, sessions[5..], 6, 5, 6);
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));
        await HoldScoresAsync(r.Mohamed, r, sessions[8..], 6);
        Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(r.Huda, r, Looks));
        await DrainOutboxAsync();
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 1, handled: 1);

        // Nothing is deleted: the first one is kept with its note.
        Assert.Equal(2, await Factory.ScalarAsync<long>("select count(*) from iep.iep_review_flags"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Closed, TryAsync(r.Huda, r, flag, "answer", Note));
    }

    /// <summary>What was held before it was judged already, whenever it is entered.</summary>
    [Theory]
    [InlineData("answer")]
    [InlineData("dismiss")]
    public async Task AfterAnAnswerOrADismissal_ItWaitsAgainOnlyAfterFourSessionsThatWereHeldSince(string action)
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 16);
        await HoldScoresAsync(r.Mohamed, r, sessions, Example);
        await DrainOutboxAsync();
        MoveToDate(Thursday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal([$"NoImprovement since {Today}"], await ListedAsync(huda));

        await ReadAsync(TryAsync(mohamed, r, await FlagAsync(huda, r, Looks), action, Note));
        await DrainOutboxAsync();
        Assert.Empty(await ListedAsync(huda));
        Assert.Empty(await ListedAsync(mohamed, "/mine"));
        await AssertWaitingAsync(huda, NoImprovementKey, waiting: 0, handled: 1);

        // Four that were held on the day before are entered now. Of the next four one is still missing.
        await HoldOnAsync(sessions[5..9], Wednesday);
        await HoldOnAsync(sessions[9..12], Thursday);
        await DrainOutboxAsync();
        Assert.Empty(await ListedAsync(huda));
        await AssertWaitingAsync(huda, NoImprovementKey, waiting: 0, handled: 1);

        await HoldOnAsync(sessions[12..13], Thursday);
        await DrainOutboxAsync();
        Assert.Equal([$"NoImprovement since {Thursday}"], await ListedAsync(huda));
        Assert.Equal([$"NoImprovement since {Thursday}"], await ListedAsync(mohamed, "/mine"));
        await AssertWaitingAsync(huda, NoImprovementKey, waiting: 1, handled: 1);

        // It is the same flag with its answer, or another one after a dismissal. The next answer takes it away again.
        JsonElement flag = await FlagAsync(huda, r, Looks);
        Assert.Equal(action == "answer" ? (Today, false) : (Thursday, true), (Text(flag, "since"), IsNull(flag, "answer")));
        await ReadAsync(TryAsync(huda, r, flag, "answer", Note));
        Assert.Empty(await ListedAsync(huda));

        async Task HoldOnAsync(JsonElement[] some, string day)
        {
            foreach (JsonElement session in some)
            {
                await ReadAsync(TryStartAsync(mohamed, session));
                await ReadAsync(TrySignSessionAsync(mohamed, session, RecordOf(day, 45, null, null, Score(Own(r.Iep, Looks), 5))));
            }
        }
    }

    [Fact]
    public async Task AnAnsweredFlagWithoutASession_WaitsAgainAfterAsManyMoreDays_AndIsToldOnce()
    {
        using Recording r = await LongRecordingAsync();
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using (HttpClient rami = await LaterAsync("rami"))
        {
            Assert.Equal([$"NoSession since {DueDay}"], await ListedAsync(rami, "/mine"));
            await ReadAsync(TryAsync(rami, r, await FlagAsync(rami, r, Shares), "answer", Note, Shares));
            await RunJobAsync(Job);
            Assert.Empty(await ListedAsync(rami, "/mine"));
            await AssertWaitingAsync(rami, NoSessionKey, waiting: 0, handled: 1);
        }

        MoveToDate("2030-02-25", 10);
        await RunJobAsync(Job);
        using (HttpClient rami = await LaterAsync("rami"))
        {
            Assert.Empty(await ListedAsync(rami, "/mine"));
        }

        MoveToDate("2030-02-26", 10);
        await RunJobAsync(Job);
        await RunJobAsync(Job);
        using HttpClient later = await LaterAsync("rami");
        Assert.Equal(["NoSession since 2030-02-26"], await ListedAsync(later, "/mine"));
        Assert.Equal([$"NoSession since {DueDay}"], await FlagsAsync(later, r, Shares));
        await AssertWaitingAsync(later, NoSessionKey, waiting: 1, handled: 1);

        // With more days it does not wait any more. The flag stays with its answer: the objective has had no session for longer than that.
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryNumbersAsync(huda, r.Iep, 4, 30));
        await DrainOutboxAsync();
        Assert.Empty(await ListedAsync(later, "/mine"));
        Assert.Equal([$"NoSession since {DueDay}"], await FlagsAsync(later, r, Shares));
        await AssertWaitingAsync(later, NoSessionKey, waiting: 0, handled: 2);
    }

    /// <summary>The target is lowered as the answer. With that the rule is met in the same save, and the flag clears.</summary>
    [Fact]
    public async Task AnAnswer_CountsAlsoOnceItsFlagHasCleared()
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 12);
        await HoldScoresAsync(r.Mohamed, r, sessions, 7, 6, 6, 6, 6);
        await DrainOutboxAsync();
        await ReadAsync(TryEditAsync(r.Mohamed, r, await FlagAsync(r.Huda, r, Looks), v => v["target"] = 6));
        Assert.StartsWith("RuleMet", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);

        await HoldScoresAsync(r.Mohamed, r, sessions[5..], 5, 5, 5);
        await DrainOutboxAsync();
        Assert.StartsWith("InProgress", await StandingAsync(r.Huda, r, Looks), StringComparison.Ordinal);
        Assert.Empty(await FlagsAsync(r.Huda, r, Looks));
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 0, handled: 1);

        await HoldScoresAsync(r.Mohamed, r, sessions[8..], 5);
        await DrainOutboxAsync();
        Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(r.Huda, r, Looks));
        await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task AnAnsweredFlagThatWaitsAgain_IsOffTheListsAndHandled_OnceTheRuleNoLongerHoldsSinceTheAnswer()
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 12);
        await HoldScoresAsync(r.Mohamed, r, sessions, Example);
        await DrainOutboxAsync();
        await ReadAsync(TryAsync(r.Mohamed, r, await FlagAsync(r.Huda, r, Looks), "answer", Note));
        await HoldScoresAsync(r.Mohamed, r, sessions[5..], 5, 5, 5, 5);
        await AssertListedAsync(isWaiting: true, handled: 1);

        await ReadAsync(TryNumbersAsync(r.Huda, r.Iep, 5, 21));
        await AssertListedAsync(isWaiting: false, handled: 2);
        await ReadAsync(TryNumbersAsync(r.Huda, r.Iep, 4, 21));
        await AssertListedAsync(isWaiting: true, handled: 2);

        // One of the four has no result of it any more.
        await ReadAsync(TryChangeSessionAsync(r.Huda, sessions[8], Record(Blank(Own(r.Iep, Looks)), Count(Own(r.Iep, Says), 3))));
        await AssertListedAsync(isWaiting: false, handled: 3);

        async Task AssertListedAsync(bool isWaiting, int handled)
        {
            await DrainOutboxAsync();
            Assert.Equal(isWaiting ? 1 : 0, (await ListedAsync(r.Huda)).Length);
            Assert.Equal(isWaiting ? 1 : 0, (await ListedAsync(r.Mohamed, "/mine")).Length);
            await AssertWaitingAsync(r.Huda, NoImprovementKey, waiting: isWaiting ? 1 : 0, handled);

            // It stays with the objective, with its answer.
            Assert.False(IsNull(await FlagAsync(r.Huda, r, Looks), "answer"));
        }
    }

    [Fact]
    public async Task WhenAnIncompleteSessionIsCompleted_AnObjectiveThatLosesItsResult_IsLookedAtInTheSameSave()
    {
        using Recording r = await LongRecordingAsync();
        MoveToDate(DueDay, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        object says = Count(Own(r.Iep, Says), 3);
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(
            mohamed, r.Sessions[0], RecordOf(DueDay, null, null, null, Score(Own(r.Iep, Looks), 5), says), finishLater: true));
        Assert.Empty(await FlagsAsync(huda, r, Looks));

        JsonElement session = await ReadAsync(TryCompleteSessionAsync(
            mohamed, r.Sessions[0], RecordOf(DueDay, 45, null, null, Blank(Own(r.Iep, Looks)), says)));

        Assert.Equal("Complete", Text(session, "status"));
        Assert.Equal([$"NoSession since {DueDay}"], await FlagsAsync(huda, r, Looks));
        Assert.Empty(await FlagsAsync(huda, r, Says));
    }

    /// <summary>The student was worked with, whatever is missing on paper.</summary>
    [Fact]
    public async Task ASessionThatIsSignedAndIncomplete_CountsForTheDays_AndADraftDoesNot()
    {
        using Recording r = await LongRecordingAsync();
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        object looks = Score(Own(r.Iep, Looks), 5);
        object withoutMinutes = RecordOf(DueDay, null, null, null, looks);

        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], withoutMinutes));
        await RunJobAsync(Job);
        Assert.Equal([Answers, Looks, Says, Shares], await FlaggedAsync(huda, r));

        JsonElement session = await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], withoutMinutes, finishLater: true));
        Assert.Equal("Incomplete", Text(session, "status"));
        await DrainOutboxAsync();
        Assert.Equal([Answers, Says, Shares], await FlaggedAsync(huda, r));
        await AssertWaitingAsync(huda, NoSessionKey, waiting: 3, handled: 1);

        // What is added to it before it is Complete counts as well.
        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], RecordOf(DueDay, null, null, null, looks, Count(Own(r.Iep, Says), 3))));
        Assert.Equal([Answers, Shares], await FlaggedAsync(huda, r));

        MoveToDate("2030-02-25", 10);
        await RunJobAsync(Job);
        using (HttpClient later = await LaterAsync("huda"))
        {
            Assert.Equal([Answers, Shares], await FlaggedAsync(later, r));
        }

        MoveToDate("2030-02-26", 10);
        await RunJobAsync(Job);
        using HttpClient last = await LaterAsync("huda");
        Assert.Equal([Answers, Looks, Says, Shares], await FlaggedAsync(last, r));
    }

    [Fact]
    public async Task ASignedSessionWithoutAHeldDate_CountsFromTheDayOfTheSignature_UntilItHasADate()
    {
        using Recording r = await LongRecordingAsync();
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        JsonElement session = await ReadAsync(TrySignSessionAsync(
            mohamed, r.Sessions[0], RecordOf(null, 45, null, null, Score(Own(r.Iep, Looks), 5)), finishLater: true));
        Assert.Equal(["HeldDate"], MissingIn(session));
        Assert.Equal([Answers, Says, Shares], await FlaggedAsync(huda, r));

        MoveToDate("2030-02-25", 10);
        await RunJobAsync(Job);
        using (HttpClient later = await LaterAsync("huda"))
        {
            Assert.Equal([Answers, Says, Shares], await FlaggedAsync(later, r));
        }

        MoveToDate("2030-02-26", 10);
        await RunJobAsync(Job);
        using HttpClient last = await LaterAsync("huda");
        using HttpClient recorder = await MohamedAsync();
        Assert.Equal([Answers, Looks, Says, Shares], await FlaggedAsync(last, r));

        // Once it has a date, that is the day: here one of the days before.
        await ReadAsync(TryRecordAsync(recorder, r.Sessions[0], RecordOf("2030-02-06", null, null, null, Score(Own(r.Iep, Looks), 5))));
        Assert.Equal([Answers, Says, Shares], await FlaggedAsync(last, r));
    }

    [Fact]
    public async Task AnOrdinaryEdit_ThatChangesTheTargetOrTheRule_AnswersEveryOpenFlag_AndAnyOtherAnswersNone()
    {
        using Recording r = await LongRecordingAsync();
        await HoldScoresAsync(r.Mohamed, r, await SessionsAsync(r, 8), Example);
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using HttpClient mohamed = await MohamedAsync();

        JsonElement iep = await ReadAsync(TryEditAsync(mohamed, r, null, v => v["priority"] = 2));
        Assert.Equal([JsonValueKind.Null, JsonValueKind.Null], AnswersIn(iep).Select(a => a.ValueKind));
        Assert.Contains($"NoImprovement since {Today}", await ListedAsync(mohamed, "/mine"));

        iep = await ReadAsync(TryEditAsync(mohamed, r, null, v => v["target"] = 8));
        Assert.Equal([(r.World.MohamedId, true), (r.World.MohamedId, true)], AnswersIn(iep).Select(a => (Id(a.GetProperty("by")), IsNull(a, "note"))));
        await DrainOutboxAsync();
        await AssertWaitingAsync(mohamed, NoImprovementKey, waiting: 0, handled: 1);

        // The flags of his two other objectives still wait.
        Assert.Equal([$"NoSession since {DueDay}", $"NoSession since {DueDay}"], await ListedAsync(mohamed, "/mine"));
        JsonElement line = (await HistoryAsync(mohamed, iep))[0];
        Assert.Equal("ObjectiveChanged", Text(line, "kind"));
        Assert.Contains(("reviewFlag", null, "NoImprovement"), ChangesOf(line));
        Assert.Contains(("reviewFlag", null, "NoSession"), ChangesOf(line));

        static JsonElement[] AnswersIn(JsonElement iep) => [.. Own(iep, Looks).GetProperty("reviewFlags").EnumerateArray().Select(f => f.GetProperty("answer"))];
    }

    [Fact]
    public async Task TheTwoFlagsOfOneObjective_AreDismissedEachByItself_AndTheDaysCountAnewFromTheDismissal()
    {
        using Recording r = await LongRecordingAsync();
        await HoldScoresAsync(r.Mohamed, r, await SessionsAsync(r, 8), Example);
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            JsonElement[] flags = [.. Own(await OnlyIepAsync(huda, r.World.Student), Looks).GetProperty("reviewFlags").EnumerateArray()];
            Assert.Equal(["NoImprovement", "NoSession"], flags.Select(f => Text(f, "kind")));

            await ReadAsync(TryAsync(huda, r, flags[0], "dismiss", Note));
            Assert.Equal([$"NoSession since {DueDay}"], await FlagsAsync(huda, r, Looks));
            await ReadAsync(TryAsync(huda, r, flags[1], "dismiss", Note));
            await RunJobAsync(Job);
            Assert.Empty(await FlagsAsync(huda, r, Looks));
        }

        MoveToDate("2030-02-25", 10);
        await RunJobAsync(Job);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            Assert.Empty(await FlagsAsync(huda, r, Looks));
        }

        MoveToDate("2030-02-26", 10);
        await RunJobAsync(Job);
        using HttpClient later = await LaterAsync("huda");
        Assert.Equal(["NoSession since 2030-02-26"], await FlagsAsync(later, r, Looks));
    }

    [Fact]
    public async Task OfTwoWhoDismissAtOnce_TheSecondFindsWhatTheFirstDid()
    {
        using Recording r = await LongRecordingAsync();
        await HoldScoresAsync(r.Mohamed, r, await SessionsAsync(r, 8), Example);
        JsonElement flag = await FlagAsync(r.Huda, r, Looks);

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryAsync(r.Mohamed, r, flag, "dismiss", Note), () => TryAsync(r.Huda, r, flag, "dismiss", "ملاحظة أخرى"));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Closed, Task.FromResult(answers[1]));
    }

    [Fact]
    public async Task AfterAReopening_OfTheIepOrOfTheObjective_TheDaysCountFromThatDay_AndWhatIsStillSoIsToldAgain()
    {
        using Recording r = await LongRecordingAsync();
        await HoldScoresAsync(r.Mohamed, r, await SessionsAsync(r, 8), Example);
        await MasterAsync(r, Says);
        MoveToDate(DueDay, 10);
        await RunJobAsync(Job);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            await ReadAsync(TryEndAnywayAsync(huda, r.Iep));
            await DrainOutboxAsync();
            await AssertWaitingAsync(huda, NoSessionKey, waiting: 0, handled: 3);
            await AssertWaitingAsync(huda, NoImprovementKey, waiting: 0, handled: 1);
            Assert.All(await AllFlagsAsync(huda, r), f => Assert.Empty(f.Flags));

            await ReadAsync(TryReopenAsync(huda, await OnlyIepAsync(huda, r.World.Student), "2030-03-31"));
            await RunJobAsync(Job);
            Assert.Equal([Looks], await FlaggedAsync(huda, r));
            Assert.Equal([$"NoImprovement since {Today}"], await FlagsAsync(huda, r, Looks));
            await AssertWaitingAsync(huda, NoImprovementKey, waiting: 1, handled: 1);
            await AssertWaitingAsync(huda, NoSessionKey, waiting: 0, handled: 3);
        }

        // Says is reopened five days after the IEP.
        MoveToDate("2030-02-10", 10);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            await ReadAsync(TryReopenObjectiveAsync(huda, r.Iep, Own(r.Iep, Says)));
        }

        MoveToDate("2030-02-26", 10);
        await RunJobAsync(Job);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            Assert.Equal([Answers, Looks, Shares], await FlaggedAsync(huda, r));
        }

        MoveToDate("2030-03-03", 10);
        await RunJobAsync(Job);
        using HttpClient later = await LaterAsync("huda");
        Assert.Equal([Answers, Looks, Says, Shares], await FlaggedAsync(later, r));
    }

    /// <summary>What was there before the migration: it fills since when each thing is so, by what was known.</summary>
    [Fact]
    public async Task WhatWasThereBefore_GetsSinceWhenItIsSo()
    {
        using Recording r = await LongRecordingAsync();
        await MeasureAsync(r, Looks, rule: (2, true));
        await HoldScoresAsync(r.Mohamed, r, r.Sessions, 10, 10);
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        await ReadAsync(TryReopenAsync(r.Huda, await OnlyIepAsync(r.Huda, r.World.Student), "2030-03-31"));

        // On the shared database, where the people are. Whatever happens, it ends with the schema of now.
        await using (AsyncServiceScope services = Factory.Services.CreateAsyncScope())
        {
            DbContext iep = services.ServiceProvider.GetServices<ModuleDbContextType>()
                .Select(t => (DbContext)services.ServiceProvider.GetRequiredService(t.ContextType)).Single(c => c.Model.GetDefaultSchema() == "iep");
            try
            {
                await iep.GetService<IMigrator>().MigrateAsync("20261228144741_ReportVersions");
            }
            finally
            {
                await iep.Database.MigrateAsync();
            }
        }

        // The id of an objective has the time of this computer, and not that of the clock of the tests.
        Assert.Equal(4, await Factory.ScalarAsync<long>(
            "select count(*) from iep.iep_objectives where \"AddedAt\" between now() - interval '10 minutes' and now() + interval '1 minute'"));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(\"RuleMetAt\") from iep.iep_objectives"));
        Assert.True(await Factory.ScalarAsync<bool>(
            "select \"RuleMetAt\" = (select max(\"SignedAt\") from iep.iep_sessions) from iep.iep_objectives where \"Status\" = 'RuleMet'"));
        Assert.True(await Factory.ScalarAsync<bool>(
            "select \"ReopenedAt\" = (select \"DoneAt\" from iep.iep_history where \"Kind\" = 'Reopened') from iep.ieps"));
    }

    // ---- what the tests share

    /// <summary>One session for each score of Looks.</summary>
    private static Task HoldScoresAsync(HttpClient client, Recording r, IEnumerable<JsonElement> sessions, params int[] scores) =>
        HoldEachAsync(client, sessions, [.. scores.Select(s => Score(Own(r.Iep, Looks), s))]);

    private static async Task<JsonElement> PendingAsync(HttpClient author, Recording r, string performance) =>
        await ReadAsync(TryWriteForAsync(author, r.Iep, new
        {
            wording = Words(new { ar = $"هدف {performance}", en = performance }), pointIds = Array.Empty<Guid>(),
            domainId = Id(Assert.Single(Services(await OnlyIepAsync(author, r.World.Student))).GetProperty("domain")),
        }));

    /// <summary>"NoSession since 2030-02-05" for each open flag.</summary>
    private static async Task<string[]> FlagsAsync(HttpClient client, Recording r, string performance) =>
        FlagsOn(Own(await OnlyIepAsync(client, r.World.Student), performance));

    private static string[] FlagsOn(JsonElement objective) =>
        [.. objective.GetProperty("reviewFlags").EnumerateArray().Select(f => $"{Text(f, "kind")} since {Text(f, "since")}")];

    private static async Task<(string Performance, string[] Flags)[]> AllFlagsAsync(HttpClient client, Recording r) =>
        [.. ObjectivesOf(await OnlyIepAsync(client, r.World.Student)).Select(o => (Text(o.GetProperty("performance"), "en")!, FlagsOn(o)))];

    /// <summary>The performances of those with an open flag, by name.</summary>
    private static async Task<string[]> FlaggedAsync(HttpClient client, Recording r) =>
        [.. (await AllFlagsAsync(client, r)).Where(f => f.Flags.Length > 0).Select(f => f.Performance).Order(StringComparer.Ordinal)];

    private static async Task<JsonElement> FlagAsync(HttpClient client, Recording r, string performance) =>
        Assert.Single(Own(await OnlyIepAsync(client, r.World.Student), performance).GetProperty("reviewFlags").EnumerateArray());

    /// <summary>The flags on the attention list, "NoSession since 2030-02-05".</summary>
    /// <param name="mine"><c>/mine</c> for that of a care team member.</param>
    private static async Task<string[]> ListedAsync(HttpClient client, string mine = "") =>
    [
        .. (await GetAsync(client, $"/api/v1/iep/attention-list{mine}")).GetProperty("worthALook").EnumerateArray()
            .Where(i => Text(i, "kind") is "NoImprovement" or "NoSession").Select(i => $"{Text(i, "kind")} since {Text(i, "since")}"),
    ];

    /// <param name="action"><c>answer</c> or <c>dismiss</c>.</param>
    private static Task<HttpResponseMessage> TryAsync(
        HttpClient client, Recording r, JsonElement flag, string action, string? note, string performance = Looks) =>
        TryPostAsync(client, r.Iep, $"objectives/{Id(Own(r.Iep, performance))}/review-flags/{Id(flag)}/{action}", new { note });

    /// <summary>Another care team member, the readers, the guardian and the Supervisor of another branch.</summary>
    private async Task AssertOnlyWhoMayAsync(Recording r, JsonElement flag, string action)
    {
        using HttpClient sara = await SaraAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.objectives.not_yours", TryAsync(r.Rami, r, flag, action, Note));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAsync(sara, r, flag, action, Note));
        foreach (HttpClient stranger in new[] { r.World.Omar, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryAsync(stranger, r, flag, action, Note));
        }
    }

    /// <summary>Saves Looks with its form, opened for the flag or, without one, by "Edit".</summary>
    private static async Task<HttpResponseMessage> TryEditAsync(HttpClient client, Recording r, JsonElement? flag, Action<JsonObject> change)
    {
        JsonElement objective = Own(await OnlyIepAsync(client, r.World.Student), Looks);
        JsonObject values = [];
        foreach (string field in new[] { "measurementType", "unit", "direction", "target", "trials", "minimumAttempts", "masteryRule", "priority" })
        {
            values[field] = JsonNode.Parse(objective.GetProperty(field).GetRawText());
        }

        values["pointIds"] = new JsonArray();
        change(values);
        return await TryPutAsync(client, r.Iep, $"objectives/{Id(objective)}", new { objective = values, reason = TargetReason, answersFlagId = flag is { } f ? Id(f) : (Guid?)null });
    }

    private static Task<HttpResponseMessage> TryNumbersAsync(HttpClient client, JsonElement iep, int? sessions, int? days) =>
        TryPutAsync(client, iep, "settings", SettingsWith(iep, s => (s["sessionsWithoutImprovement"], s["daysWithoutSession"]) = (sessions, days)));

    private static (int?, int?) NumbersOf(JsonElement iep) =>
        (Number(iep.GetProperty("settings"), "sessionsWithoutImprovement"), Number(iep.GetProperty("settings"), "daysWithoutSession"));
}
