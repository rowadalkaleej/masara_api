using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 99: the one follow-up check of a Mastered objective. It is mastered on Tuesday, and in most of these tests the check is a day later,
/// so that the IEP still runs.</summary>
public sealed class FollowUpCheckTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string NotReachedKey = "iep.check_not_reached";
    private const string MasteredCode = "iep.session_results.mastered";
    private const string BeforeCheck = "iep.session_results.before_check";

    private static readonly string[] ProgressOnly = ["Progress"];

    [Fact]
    public async Task OnItsDay_TheCheckIsDue_AndTakesOneResult_ThatCountsInNoFigure()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5));
        await DaysAsync(r, 1);
        await MasterAsync(r, Looks);

        // Another setting moves no day that is set, and without one there is no check.
        await DaysAsync(r, null);
        JsonElement iep = await MasterAsync(r, Answers);
        Assert.True(IsNull(Own(iep, Answers).GetProperty("mastery"), "followUpCheck"));
        await ReadAsync(TryPutAsync(r.Huda, iep, "guardian-view", new { guardianSees = ProgressOnly }));
        foreach (HttpClient reader in new[] { r.Huda, r.Mohamed })
        {
            Assert.Equal((Wednesday, false, null, null), await CheckAsync(reader, r));
        }

        MoveToDate(Wednesday, 1);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient rami = await LaterAsync("rami");
        foreach (HttpClient reader in new[] { huda, mohamed, rami })
        {
            Assert.Equal((Wednesday, true, null, null), await CheckAsync(reader, r));
        }

        JsonElement session = await ReadSessionAsync(mohamed, r.Sessions[1]);
        Assert.Equal((true, false), (Is(Card(session, Looks), "isFollowUpCheck"), Is(Card(session, Says), "isFollowUpCheck")));
        session = await ReadAsync(TryStartAsync(mohamed, session));
        Assert.Equal((true, "Mastered", null), (Is(Card(session, Looks), "canRecord"), Text(Card(session, Looks), "status"), Text(Card(session, Looks), "notRecordedBecause")));
        Assert.Equal((false, "Mastered"), (Is(Card(session, Answers), "canRecord"), Text(Card(session, Answers), "notRecordedBecause")));

        // Not in a session of the day before, and neither does a session that has it go there.
        await AssertRefusedAsync(HttpStatusCode.Conflict, BeforeCheck, TryRecordAsync(mohamed, session, Record(Score(Own(r.Iep, Looks), 10))));
        session = await ReadAsync(TryRecordAsync(mohamed, session, OnWednesday(Score(Own(r.Iep, Looks), 10))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, BeforeCheck, TryRecordAsync(mohamed, session, Record()));
        string before = AverageOf((await OnlyIepAsync(huda, r.World.Student)).GetProperty("progress"));

        session = await ReadAsync(TrySignSessionAsync(mohamed, session, OnWednesday()));

        Assert.Equal(("Complete", "10", true), (Text(session, "status"), ResultOf(session, Looks), Is(Card(session, Looks), "isFollowUpCheck")));
        Assert.Equal((Wednesday, false, 10m, true), await CheckAsync(mohamed, r));
        Assert.Equal("Mastered -% of 0, 5", await StandingAsync(huda, r, Looks));
        Assert.Equal(before, AverageOf((await OnlyIepAsync(huda, r.World.Student)).GetProperty("progress")));
        JsonElement chart = await ChartAsync(huda, r);
        Assert.Equal([(Today, 5m)], PointsIn(chart, "points"));
        Assert.Equal([(Wednesday, 10m)], PointsIn(chart, "followUpChecks"));

        // There is no second one, for a Supervisor neither.
        JsonElement other = await ReadAsync(TryStartAsync(mohamed, r.Sessions[2]));
        Assert.Equal((false, "Mastered"), (Is(Card(other, Looks), "canRecord"), Text(Card(other, Looks), "notRecordedBecause")));
        foreach (HttpClient client in new[] { mohamed, huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, MasteredCode, TryRecordAsync(client, other, OnWednesday(Score(Own(r.Iep, Looks), 9))));
        }

        // The family reads that it is Mastered, and nothing of who, why or a check. A printed copy can reach them.
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        string mine = (await GetAsync(guardian, $"/api/v1/iep/my-children/{r.World.Student}/ieps")).GetRawText();
        Assert.Contains("\"Mastered\"", mine, StringComparison.Ordinal);
        Assert.All(["followUp", "checkOn", "isDue", "isHolding"], hidden => Assert.DoesNotContain(hidden, mine, StringComparison.OrdinalIgnoreCase));
        JsonElement printed = Own((await GetAsync(huda, $"{IepUrl(Id(r.Iep))}/print")).GetProperty("iep"), Looks);
        Assert.Equal(("Mastered", true), (printed.GetProperty("status").GetString(), IsNull(printed, "mastery")));
    }

    [Fact]
    public async Task ACheckThatDoesNotReachTheTarget_IsToldToTheSupervisors_AndChangesNothing_AndAReopeningEndsIt()
    {
        using Recording r = await RecordingAsync();
        using HttpClient first = await StaffAsync(r.World.Ahmed, "reem", Supervisor, Riyadh);
        await MeasureAsync(r, Looks, baseline: 0);
        await DaysAsync(r, 1);
        await MasterAsync(r, Looks);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient reem = await LaterAsync("reem");
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));

        JsonElement session = await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], OnWednesday(Score(Own(r.Iep, Looks), 4))));

        Assert.Equal((Wednesday, false, 4m, false), await CheckAsync(huda, r));
        Assert.StartsWith("Mastered", await StandingAsync(huda, r, Looks), StringComparison.Ordinal);
        await AssertToldAsync(hudas: (1, 0), reems: (1, 0));
        JsonElement told = Assert.Single(await ToldAsync(reem, NotReachedKey));
        Assert.Equal(IepLink(r.Iep), Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);

        // Another change that still does not reach it is told to nobody. One that does ends what they were told.
        await ReadAsync(TryChangeSessionAsync(huda, session, OnWednesday(Score(Own(r.Iep, Looks), 6))));
        await AssertToldAsync(hudas: (1, 0), reems: (1, 0));
        await ReadAsync(TryChangeSessionAsync(huda, session, OnWednesday(Score(Own(r.Iep, Looks), 10))));
        Assert.Equal((Wednesday, false, 10m, true), await CheckAsync(huda, r));
        await AssertToldAsync(hudas: (0, 1), reems: (0, 1));
        await ReadAsync(TryChangeSessionAsync(huda, session, OnWednesday(Score(Own(r.Iep, Looks), 7))));
        await AssertToldAsync(hudas: (0, 1), reems: (1, 1));
        Assert.Empty(await ToldAsync(mohamed, NotReachedKey));

        // It stays a check on the chart, and does not become a normal result.
        await ReadAsync(TryReopenObjectiveAsync(huda, r.Iep, Own(r.Iep, Looks)));
        await AssertToldAsync(hudas: (0, 1), reems: (0, 2));
        Assert.Equal("InProgress 0% of 0, -", await StandingAsync(mohamed, r, Looks));
        JsonElement chart = await ChartAsync(mohamed, r);
        Assert.Empty(PointsIn(chart, "points"));
        Assert.Equal([(Wednesday, 7m)], PointsIn(chart, "followUpChecks"));

        // So there is a chart, which a printed copy does not tell of.
        Assert.True(Is(Own(await OnlyIepAsync(mohamed, r.World.Student), Looks).GetProperty("progress"), "hasResults"));
        JsonElement printed = Own((await GetAsync(huda, $"{IepUrl(Id(r.Iep))}/print")).GetProperty("iep"), Looks);
        Assert.False(Is(printed.GetProperty("progress"), "hasResults"));

        // Mastered again, it gets another day and one more check.
        await ReadAsync(TryMasterAsync(huda, r.Iep, Own(r.Iep, Looks), "عادت المهارة."));
        MoveToDate(Thursday, 10);
        using HttpClient later = await MohamedAsync();
        Assert.Equal((Thursday, true, null, null), await CheckAsync(later, r));
        await ReadAsync(TryStartAsync(later, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(later, r.Sessions[1], RecordOf(Thursday, 45, null, null, Score(Own(r.Iep, Looks), 10))));
        Assert.Equal((Thursday, false, 10m, true), await CheckAsync(later, r));
        Assert.Equal([(Wednesday, 7m), (Thursday, 10m)], PointsIn(await ChartAsync(later, r), "followUpChecks"));

        async Task AssertToldAsync((int Waiting, int Handled) hudas, (int Waiting, int Handled) reems)
        {
            await DrainOutboxAsync();
            await AssertWaitingAsync(huda, NotReachedKey, hudas.Waiting, hudas.Handled);
            await AssertWaitingAsync(reem, NotReachedKey, reems.Waiting, reems.Handled);
        }
    }

    [Fact]
    public async Task ACheckThatWasProposed_AndIsAcceptedAfterAReopening_StaysACheck_AndCountsNowhere()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, baseline: 0, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5));
        await DaysAsync(r, 1);
        await MasterAsync(r, Looks);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        JsonElement proposed = await ProposeCheckAsync(r, mohamed, r.Sessions[1]);
        await ReadAsync(TryReopenObjectiveAsync(huda, r.Iep, Own(r.Iep, Looks)));
        string standing = await StandingAsync(huda, r, Looks);
        string average = AverageOf((await OnlyIepAsync(huda, r.World.Student)).GetProperty("progress"));

        JsonElement accepted = await ReadAsync(TryAcceptAsync(huda, proposed, ChangesIn(proposed)[0]));

        // As a normal result it would meet the rule.
        Assert.Equal(("10", true), (ResultOf(accepted, Looks), Is(Card(accepted, Looks), "isFollowUpCheck")));
        Assert.Equal("InProgress 50% of 1, 5", standing);
        Assert.Equal(standing, await StandingAsync(huda, r, Looks));
        Assert.Equal(average, AverageOf((await OnlyIepAsync(huda, r.World.Student)).GetProperty("progress")));
        JsonElement chart = await ChartAsync(huda, r);
        Assert.Equal([(Today, 5m)], PointsIn(chart, "points"));
        Assert.Equal([(Wednesday, 10m)], PointsIn(chart, "followUpChecks"));

        // Cleared and entered again, it is what an objective that is worked on gets: an ordinary result.
        await ReadAsync(TryChangeSessionAsync(huda, accepted, OnWednesday(Blank(Own(r.Iep, Looks)))));
        await ReadAsync(TryChangeSessionAsync(huda, accepted, OnWednesday(Score(Own(r.Iep, Looks), 9))));
        chart = await ChartAsync(huda, r);
        Assert.Equal([(Today, 5m), (Wednesday, 9m)], PointsIn(chart, "points"));
        Assert.Empty(PointsIn(chart, "followUpChecks"));
    }

    [Fact]
    public async Task ACheckThatWasProposed_IsNoSecondOne_AlsoAfterAReopening()
    {
        using Recording r = await RecordingAsync();
        await DaysAsync(r, 1);
        await MasterAsync(r, Looks);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        JsonElement proposed = await ProposeCheckAsync(r, mohamed, r.Sessions[0]);
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], OnWednesday(Score(Own(r.Iep, Looks), 9))));

        await AssertRefusedAsync(HttpStatusCode.Conflict, MasteredCode, TryAcceptAsync(huda, proposed, ChangesIn(proposed)[0]));
        await ReadAsync(TryReopenObjectiveAsync(huda, r.Iep, Own(r.Iep, Looks)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, MasteredCode, TryAcceptAsync(huda, proposed, ChangesIn(proposed)[0]));

        Assert.Equal([(Wednesday, 9m)], PointsIn(await ChartAsync(huda, r), "followUpChecks"));
        await ReadAsync(TryRejectAsync(huda, proposed, ChangesIn(proposed)[0]));
    }

    /// <summary>At the target is enough when lower is better, and with too few attempts the result says neither.</summary>
    [Fact]
    public async Task LowerIsBetter_HoldsAtTheTarget_AndTooFewAttemptsSayNeither()
    {
        using Recording r = await RecordingAsync();
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Says), v => (v["direction"], v["target"]) = ("LowerIsBetter", 5)));
        await DaysAsync(r, 1);
        await MasterAsync(r, Says);
        await MasterAsync(r, Answers);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryStartAsync(huda, r.Sessions[0]));

        // A Supervisor records it as well.
        await ReadAsync(TrySignSessionAsync(huda, r.Sessions[0], OnWednesday(Count(Own(r.Iep, Says), 5), Percent(Own(r.Iep, Answers), 1, 3))));

        Assert.Equal((Wednesday, false, 5m, true), await CheckAsync(huda, r, Says));
        Assert.Equal((Wednesday, false, 33.33m, null), await CheckAsync(huda, r, Answers));
        JsonElement check = Own(await OnlyIepAsync(huda, r.World.Student), Answers).GetProperty("mastery").GetProperty("followUpCheck");
        Assert.True(Is(check, "isBelowMinimum"));
        Assert.Equal(0, await RaisedAsync("FollowUpCheckChanged"));
    }

    [Fact]
    public async Task ACheckInADraft_KeepsItsPlace_UntilItIsCleared_AlsoForTwoAtOnce_AndTheDatabaseKeepsItSo()
    {
        using Recording r = await RecordingAsync();
        await DaysAsync(r, 1);
        await MasterAsync(r, Looks);
        MoveToDate(Wednesday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient rami = await LaterAsync("rami");
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TryEnterAsHeldAsync(mohamed, r.Sessions[1]));

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World,
            () => TryRecordAsync(mohamed, r.Sessions[0], OnWednesday(Score(Own(r.Iep, Looks), 9))),
            () => TryRecordAsync(mohamed, r.Sessions[1], OnWednesday(Score(Own(r.Iep, Looks), 8))));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, MasteredCode, Task.FromResult(answers[1]));
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            """
            insert into iep.iep_session_results ("SessionId", "ObjectiveId", "MeasurementType", "Score", "CheckOfMastery")
                select @other, "ObjectiveId", "MeasurementType", "Score", "CheckOfMastery" from iep.iep_session_results where "SessionId" = @session
            """,
            ("other", Id(r.Sessions[1])), ("session", Id(r.Sessions[0]))));
        Assert.Equal("ux_iep_session_results_one_check", refused.ConstraintName);

        // Rami does not read the Draft, and nothing tells of it.
        Assert.Equal((Wednesday, true, null, null), await CheckAsync(rami, r));

        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], OnWednesday(Blank(Own(r.Iep, Looks)))));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], OnWednesday(Score(Own(r.Iep, Looks), 10))));
        Assert.Equal((Wednesday, false, 10m, true), await CheckAsync(rami, r));
    }

    [Fact]
    public async Task WhenTheIepEndedBeforeTheDay_NoCheckIsAskedFor()
    {
        using Recording r = await RecordingAsync();
        await MasterAsync(r, Looks);

        MoveToDate("2030-02-12", 10);
        await RunCompletionsAsync();

        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal("Completed", Text(await OnlyIepAsync(huda, r.World.Student), "status"));
        Assert.Equal(("2030-02-12", false, null, null), await CheckAsync(huda, r));
        Assert.Equal(("2030-02-12", false, null, null), await CheckAsync(mohamed, r));
    }

    [Fact]
    public async Task TheDaysToTheCheck_AreChangedByASupervisor_AndNotByWhoOnlyReads()
    {
        using Recording r = await RecordingAsync();
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal(28, Number(iep.GetProperty("settings"), "followUpCheckDays"));
        await AssertOnlySupervisorsAsync(r.World, iep, (HttpMethod.Put, "settings", SettingsWith(iep, s => s["followUpCheckDays"] = 5)));

        await DaysAsync(r, null);

        JsonElement line = (await HistoryAsync(r.Huda, iep))[0];
        Assert.Equal(("SettingsChanged", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("followUpCheckDays", "28", null)], ChangesOf(line));
        Assert.StartsWith(Today, Text(line, "at"), StringComparison.Ordinal);
    }

    /// <summary>Huda sets how many days after the mastery the check is; null for none.</summary>
    private static async Task DaysAsync(Recording r, int? days)
    {
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        await ReadAsync(TryPutAsync(r.Huda, iep, "settings", SettingsWith(iep, s => s["followUpCheckDays"] = days)));
    }

    /// <summary>The session once it is Complete without a result for Looks, and this person proposed 10 for it: its follow-up check.</summary>
    private static async Task<JsonElement> ProposeCheckAsync(Recording r, HttpClient client, JsonElement session)
    {
        await ReadAsync(TryStartAsync(client, session));
        await ReadAsync(TrySignSessionAsync(client, session, OnWednesday(Percent(Own(r.Iep, Answers), 1, 5))));
        return await ReadAsync(TryChangeSessionAsync(client, session, OnWednesday(Score(Own(r.Iep, Looks), 10))));
    }

    private static object OnWednesday(params object[] results) => RecordOf(Wednesday, 45, null, null, results);

    /// <summary>The day of the check, whether it is due, its result, and whether the skill is still holding.</summary>
    private static async Task<(string? On, bool IsDue, decimal? Result, bool? IsHolding)> CheckAsync(HttpClient client, Recording r, string performance = Looks)
    {
        JsonElement check = Own(await OnlyIepAsync(client, r.World.Student), performance).GetProperty("mastery").GetProperty("followUpCheck");
        return (Text(check, "checkOn"), Is(check, "isDue"), IsNull(check, "result") ? null : NumberOf(check.GetProperty("result"), "value"),
            IsNull(check, "isHolding") ? null : Is(check, "isHolding"));
    }

    private static Task<JsonElement> ChartAsync(HttpClient client, Recording r) =>
        GetAsync(client, $"{IepUrl(Id(r.Iep))}/objectives/{Id(Own(r.Iep, Looks))}/chart");

    private static (string? Date, decimal? Value)[] PointsIn(JsonElement chart, string list) =>
        [.. chart.GetProperty(list).EnumerateArray().Select(p => (Text(p, "heldDate"), NumberOf(p, "value")))];
}
