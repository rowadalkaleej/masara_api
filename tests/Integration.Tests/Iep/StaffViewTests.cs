using System.Net;
using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 103: the staff view of a progress report. What waits for a Supervisor, what there is to know, who sees it and who decides.</summary>
public sealed class StaffViewTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string ChangeReason = "STAFF-REASON";

    /// <summary>None of the last four is better than the first.</summary>
    private static readonly int[] WithoutImprovement = [6, 5, 6, 4, 6];

    [Fact]
    public async Task ASupervisorClearsEachDecision_ByWhatTheReportSaysOfIt()
    {
        using Recording r = await RecordingAsync();
        await RuleMetAsync(r);
        await ProposeAsync(r, 1);
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);

        Assert.True(Is(draft, "canDecide"));
        JsonElement toConfirm = Assert.Single(MasteryIn(draft));
        Assert.Equal(Says, Text(toConfirm.GetProperty("performance"), "en"));
        JsonElement change = Assert.Single(ChangesOn(draft));
        Assert.Equal((Id(r.Sessions[1]), 2, r.World.MohamedId),
            (Id(change.GetProperty("session")), Number(change.GetProperty("session"), "number"), Id(change.GetProperty("by"))));
        Assert.Equal((5, 8), (ScoreIn(change, "before"), ScoreIn(change, "after")));

        // Each with the version that the report has of it.
        await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Says), version: DecisionsOf(draft).GetProperty("iepVersion").GetUInt32()));
        draft = await GetAsync(r.Huda, ReportUrl(draft));
        Assert.Empty(MasteryIn(draft));
        Assert.Single(ChangesOn(draft));

        await ReadAsync(SendVersionedAsync(
            r.Huda, HttpMethod.Post, SessionUrl(r.Sessions[1], $"/changes/{change.GetProperty("changeId").GetGuid()}/accept"), null,
            change.GetProperty("session").GetProperty("version").GetUInt32()));
        draft = await GetAsync(r.Huda, ReportUrl(draft));
        Assert.Empty(ChangesOn(draft));

        // On a published one the third is an updated version. Once that is out, nothing waits on it, and nothing on the older one.
        JsonElement first = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));
        Assert.False(Is(first, "dataChanged"));
        await ReadAsync(TryChangeSessionAsync(r.Huda, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 9))));
        first = await GetAsync(r.Huda, ReportUrl(first));
        Assert.Equal((true, true, true), (Is(first, "canDecide"), Is(first, "dataChanged"), Is(first, "canMakeNewVersion")));
        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created)));
        Assert.Equal((true, false), (Is(next, "canDecide"), Is(next, "dataChanged")));
        AssertHasNoStaffView(await GetAsync(r.Huda, ReportUrl(first)));
        AssertHasNoStaffView(await ReadAsync(TryWithdrawAsync(r.Huda, next)));
        AssertHasNoStaffView(await ReadAsync(TryDiscardAsync(r.Huda, await CreateAsync(r.Huda, r.Iep), "لا داعي.")));
    }

    [Fact]
    public async Task AChangeWaits_OnTheReportsOfTheDayThatTheSessionWasHeldOn_AndOfTheOneItWouldBe()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        object onThursday = RecordOf(Thursday, 45, null, null, Score(Own(r.Iep, Looks), 6));
        foreach (JsonElement session in r.Sessions[1..3])
        {
            await ReadAsync(TryStartAsync(mohamed, session));
            await ReadAsync(TrySignSessionAsync(mohamed, session, onThursday));
        }

        await ReadAsync(TryChangeSessionAsync(mohamed, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 6))));
        await ReadAsync(TryChangeSessionAsync(mohamed, r.Sessions[2], RecordOf(Thursday, 45, null, null, Score(Own(r.Iep, Looks), 7))));

        JsonElement ofTuesday = Assert.Single(ChangesOn(await CreateAsync(huda, r.Iep)));
        Assert.Equal(2, Number(ofTuesday.GetProperty("session"), "number"));
        Assert.Equal((Thursday, Today), (Text(ofTuesday.GetProperty("before"), "heldDate"), Text(ofTuesday.GetProperty("after"), "heldDate")));
        Assert.Equal("2 3", string.Join(' ', ChangesOn(await CreateAsync(huda, r.Iep, Thursday, Thursday)).Select(c => Number(c.GetProperty("session"), "number"))));
    }

    [Fact]
    public async Task ForInformation_AreTheFlags_TheUnfinishedSessions_AndThoseEnteredLate_OfThePeriod()
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 10);
        await HoldEachAsync(r.Mohamed, sessions, [.. WithoutImprovement.Select(s => Score(Own(r.Iep, Looks), s))]);
        await StartAndLeaveAsync(r.Mohamed, sessions[5]);
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[6]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, sessions[6], Record(), finishLater: true));

        // Eight days later one is entered for the first day, and one of that later day is not finished.
        MoveToDate("2030-01-23", 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryStartAsync(mohamed, sessions[7]));
        await ReadAsync(TrySignSessionAsync(mohamed, sessions[7], Record(Score(Own(r.Iep, Looks), 6))));
        await StartAndLeaveAsync(mohamed, sessions[8], "2030-01-23");

        // Session 10 is entered on the seventh day after it was held, which is not late yet.
        await ReadAsync(TryStartAsync(mohamed, sessions[9]));
        await ReadAsync(TrySignSessionAsync(mohamed, sessions[9], RecordOf(Wednesday, 45, null, null, Score(Own(r.Iep, Looks), 6))));

        JsonElement information = InformationOf(await CreateAsync(huda, r.Iep));

        JsonElement flag = Assert.Single(information.GetProperty("flags").EnumerateArray().ToArray());
        Assert.Equal((Looks, "NoImprovement", Today, Id(Own(r.Iep, Looks))),
            (Text(flag.GetProperty("performance"), "en"), Text(flag, "kind"), Text(flag, "since"), flag.GetProperty("objectiveId").GetGuid()));
        Assert.Equal([$"6 Draft {Today}", $"7 Incomplete {Today}", $"8 Complete {Today} late"], SessionsIn(information));

        information = InformationOf(await CreateAsync(huda, r.Iep, Today, "2030-01-23"));
        Assert.Equal([$"6 Draft {Today}", $"7 Incomplete {Today}", $"8 Complete {Today} late", "9 Draft 2030-01-23"], SessionsIn(information));
    }

    [Fact]
    public async Task AProposalToRemoveAFile_WaitsOnTheReportOfItsSession_UntilASupervisorAccepts()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await SessionFileTestBase.CompleteWithFileAsync(r);
        JsonElement file = await ProposeRemovalAsync(r, session);
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], RecordOf(Thursday, 45, null, null, Score(Own(r.Iep, Looks), 6))));

        JsonElement report = await CreateAsync(huda, r.Iep);

        JsonElement removal = Assert.Single(RemovalsOn(report));
        Assert.Equal((Id(session), "Photo", Text(file, "fileName"), ChangeReason, r.World.MohamedId),
            (Id(removal.GetProperty("session")), Text(removal, "kind"), Text(removal, "fileName"), Text(removal, "reason"), Id(removal.GetProperty("by"))));
        Assert.Empty(RemovalsOn(await CreateAsync(huda, r.Iep, Thursday, Thursday)));

        await ReadAsync(TryAcceptRemovalAsync(huda, session, removal));
        Assert.Empty(RemovalsOn(await GetAsync(huda, ReportUrl(report))));
    }

    [Fact]
    public async Task WhetherAVersionCanBeMade_IsTheSameForEveryReader_AlsoAfterAReopening()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        JsonElement report = await ReadDraftAsync(r.Huda, Assert.Single(await ListAsync(r.Huda, ToPublish)));
        report = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, report, Letter))));
        HttpClient[] readers = [r.Huda, r.World.Layla, r.Mohamed, sara, r.World.Ahmed];
        await AssertAllowsAsync(true, isChanged: false);

        // Reopened, a new final report comes in its place, so nobody waits for a decision about this one.
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));
        await ReadAsync(TryChangeSessionAsync(r.Huda, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 9))));
        await AssertAllowsAsync(false, isChanged: true);

        // Its Draft waits once the IEP ended again. Who may not read that is not told of it.
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        await AssertAllowsAsync(true, isChanged: true);
        JsonElement read = await GetAsync(sara, ReportUrl(report));
        Assert.Single(read.GetProperty("versions").EnumerateArray().ToArray());
        Assert.False(Is(await GetAsync(r.Huda, ReportUrl(report)), "canMakeNewVersion"));

        async Task AssertAllowsAsync(bool allows, bool isChanged)
        {
            foreach (HttpClient reader in readers)
            {
                JsonElement read = await GetAsync(reader, ReportUrl(report));
                Assert.Equal((allows, isChanged), (Is(read, "allowsNewVersion"), Is(read, "dataChanged")));
            }
        }
    }

    /// <summary>The held date of a Draft session is for who may record it. For the others the session is where it was planned.</summary>
    [Fact]
    public async Task ADraftSession_GivesItsHeldDateToNobodyWhoMayNotReadIt()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Today), (3, Wednesday));
        await StartAndLeaveAsync(r.Mohamed, r.Sessions[1]);
        await StartAndLeaveAsync(r.Mohamed, r.Sessions[2]);
        await StartAndLeaveAsync(r.Mohamed, r.Sessions[3]);
        JsonElement report = await CreateAsync(r.Huda, r.Iep);

        foreach (HttpClient reader in new[] { r.Huda, r.Mohamed })
        {
            Assert.Equal([$"2 Draft {Today}", $"3 Draft {Today}", $"4 Draft {Today}"], SessionsIn(InformationOf(await GetAsync(reader, ReportUrl(report)))));
        }

        JsonElement read = Assert.Single(InformationOf(await GetAsync(r.Rami, ReportUrl(report))).GetProperty("sessions").EnumerateArray().ToArray());
        Assert.Equal((2, true, Today), (Number(read, "number"), IsNull(read, "heldDate"), Text(read, "plannedDate")));
    }

    [Fact]
    public async Task EveryReaderSeesWhatWaits_OnAPublishedReport_AndOnlyTheSupervisorsDecide()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient father = await FatherAsync();
        using HttpClient platform = await AdminAsync();
        using HttpClient clerk = await StaffAsync(r.World.Ahmed, "clerk", "administrative_staff", Riyadh);
        await RuleMetAsync(r);
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement proposed = await ProposeAsync(r, 1);
        JsonElement change = ChangesIn(proposed)[0];
        JsonElement withFile = await SessionFileTestBase.CompleteWithFileAsync(r, 2);
        await ProposeRemovalAsync(r, withFile);
        JsonElement removal = Assert.Single(RemovalsOn(await GetAsync(r.Huda, ReportUrl(report))));

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            await AssertSeesAsync(supervisor, canDecide: true);
        }

        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, sara, coordinator, r.World.Ahmed })
        {
            await AssertSeesAsync(reader, canDecide: false);
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryMasterAsync(reader, r.Iep, Own(r.Iep, Says)));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAcceptAsync(reader, proposed, change));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryAcceptRemovalAsync(reader, withFile, removal));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryNewVersionAsync(reader, report));
        }

        foreach (HttpClient outsider in new[] { r.World.Omar, father, platform, clerk })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(outsider, ReportUrl(report)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryMasterAsync(outsider, r.Iep, Own(r.Iep, Says)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryAcceptAsync(outsider, proposed, change));
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryAcceptRemovalAsync(outsider, withFile, removal));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryNewVersionAsync(outsider, report));
        }

        // The Draft of the next version is read by the care team too, and by none of those who only read the IEP.
        JsonElement next = await ReadAsync(TryNewVersionAsync(r.Huda, report), HttpStatusCode.Created);
        foreach (HttpClient member in new[] { r.Mohamed, r.Rami })
        {
            Assert.False(Is(await GetAsync(member, ReportUrl(next)), "canDecide"));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPublishAsync(member, next));
        }

        foreach (HttpClient reader in new[] { sara, coordinator, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(reader, ReportUrl(next)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryPublishAsync(reader, next));
        }

        await AssertSeesAsync(r.Huda, canDecide: true);

        // Who left the care team has nothing of the student any more.
        await RemoveMemberAsync(r.World.Layla, r.World.Student, r.RamiId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(r.Rami, ReportUrl(report)));

        // A deactivated branch is out of reach of its staff and of the Supervisors. They name no branch: one that is deactivated is refused before anything else.
        await SendAsync(r.World.Ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
        foreach (HttpClient reader in new[] { r.Huda, r.World.Layla, r.Mohamed, sara, coordinator })
        {
            reader.WorkIn(null);
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(reader, ReportUrl(report)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryNewVersionAsync(reader, report));
        }

        async Task AssertSeesAsync(HttpClient client, bool canDecide)
        {
            JsonElement read = await GetAsync(client, ReportUrl(report));
            Assert.Equal((canDecide, 1, 1, 1), (Is(read, "canDecide"), MasteryIn(read).Length, ChangesOn(read).Length, RemovalsOn(read).Length));
        }
    }

    [Fact]
    public async Task AGuardian_GetsNothingOfTheStaffView_AndNeitherDoesTheLetter()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await ShowAsync(r.Huda, r.Iep, "GoalsAndObjectives", "Progress", "Services", "FamilyRole");
        await RuleMetAsync(r);
        await ReadAsync(TryChangeSessionAsync(r.Mohamed, await CompleteAsync(r, 1), Record(Score(Own(r.Iep, Looks), 8)), ChangeReason));
        await StartAndLeaveAsync(r.Mohamed, r.Sessions[2]);
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        await ReadAsync(TryNoteAsync(r.Mohamed, draft, Own(r.Iep, Looks), "TEAM-ONLY"));
        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));
        Assert.Contains(ChangeReason, DecisionsOf(report).GetRawText(), StringComparison.Ordinal);
        Assert.NotEmpty(SessionsIn(InformationOf(report)));

        // Rami is a guardian of Salem too. As one he reads what the father reads, and as a teacher of his care team what the staff do.
        await SendAsync(r.World.Ahmed, HttpMethod.Post, $"{Students}/{r.World.Student}/parents",
            new { userId = r.RamiId, link = new { relation = "Uncle", hasAccess = true } }, HttpStatusCode.Created);
        Assert.Contains(ChangeReason, DecisionsOf(await GetAsync(r.Rami, ReportUrl(report))).GetRawText(), StringComparison.Ordinal);

        string[] staffOnly =
        [
            "decisions", "information", "canDecide", "allowsNewVersion", "dataChanged", "RuleMet", "flags", "note", "TEAM-ONLY", ChangeReason, $"{Id(r.Sessions[1])}",
        ];
        List<string> answers = [ContentOf(report).GetRawText()];
        foreach (HttpClient guardian in new[] { father, r.Rami })
        {
            foreach (string url in new[] { MyReports(r.World.Student), Unopened, MyReport(r.World.Student, report) })
            {
                string answer = (await GetAsync(guardian, url)).GetRawText();
                Assert.Contains($"{Id(report)}", answer, StringComparison.Ordinal);
                answers.Add(answer);
            }
        }

        foreach (string answer in answers)
        {
            Assert.All(staffOnly, hidden => Assert.DoesNotContain($"\"{hidden}\"", answer, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task ReadingAReport_TakesTheSameQueries_HoweverMuchWaitsAndHowManySessionsThereAre()
    {
        using Recording r = await LongRecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 12);
        await RuleMetAsync(r);
        await ProposeAsync(r, 1);
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[2]));
        await SessionFileTestBase.AddFileAsync(r.Mohamed, sessions[2], "Photo");
        await ProposeRemovalAsync(r, await ReadAsync(TrySignSessionAsync(r.Mohamed, sessions[2], Record(), finishLater: true)));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);

        // Once before it counts: the check of her sign-in is cached for a few seconds only.
        await GetAsync(r.Huda, ReportUrl(report));
        using QueryCounter queries = new();
        await GetAsync(r.Huda, ReportUrl(report));
        int forFew = queries.Count;
        foreach (JsonElement session in sessions[3..7])
        {
            await ReadAsync(TryStartAsync(r.Mohamed, session));
            JsonElement complete = await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Record(Score(Own(r.Iep, Looks), 5))));
            await ReadAsync(TryChangeSessionAsync(r.Mohamed, complete, Record(Score(Own(r.Iep, Looks), 8))));
        }

        foreach (JsonElement session in sessions[7..11])
        {
            await StartAndLeaveAsync(r.Mohamed, session);
        }

        // Looks has not improved in five sessions by now, and Answers is Rule met too.
        await MeasureAsync(r, Answers, target: 50, rule: (1, true));
        JsonElement withFile = await SessionFileTestBase.CompleteWithFileAsync(r with { Sessions = sessions }, 11);
        await ProposeRemovalAsync(r, withFile);
        await ReadAsync(TryChangeSessionAsync(r.Huda, withFile, Record(Score(Own(r.Iep, Looks), 5), Percent(Own(r.Iep, Answers), 8, 10))));

        await GetAsync(r.Huda, ReportUrl(report));
        queries.Reset();
        JsonElement read = await GetAsync(r.Huda, ReportUrl(report));

        Assert.Equal((5, 5, 2, 2, 1), (ChangesOn(read).Length, SessionsIn(InformationOf(read)).Length, MasteryIn(read).Length, RemovalsOn(read).Length,
            InformationOf(read).GetProperty("flags").GetArrayLength()));
        Assert.Equal(forFew, queries.Count);
    }

    /// <summary>The first session makes Says Rule met.</summary>
    private static async Task RuleMetAsync(Recording r)
    {
        await MeasureAsync(r, Says, target: 5, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Count(Own(r.Iep, Says), 5));
    }

    /// <summary>The one file of the session, once Mohamed proposed to remove it for <see cref="ChangeReason"/>.</summary>
    private static async Task<JsonElement> ProposeRemovalAsync(Recording r, JsonElement session)
    {
        JsonElement file = Assert.Single(session.GetProperty("files").EnumerateArray().ToArray());
        await ReadAsync(SendVersionedAsync(r.Mohamed, HttpMethod.Post, SessionUrl(session, $"/files/{Id(file)}/remove"), new { reason = ChangeReason }, null));
        return file;
    }

    /// <param name="removal">As the report has it.</param>
    private static Task<HttpResponseMessage> TryAcceptRemovalAsync(HttpClient client, JsonElement session, JsonElement removal) => SendVersionedAsync(
        client, HttpMethod.Post, SessionUrl(session, $"/file-removals/{removal.GetProperty("removalId").GetGuid()}/accept"), null, null);

    // ---- reading it

    private static JsonElement DecisionsOf(JsonElement report) => report.GetProperty("decisions");

    private static JsonElement InformationOf(JsonElement report) => report.GetProperty("information");

    private static JsonElement[] MasteryIn(JsonElement report) => [.. DecisionsOf(report).GetProperty("mastery").EnumerateArray()];

    private static JsonElement[] ChangesOn(JsonElement report) => [.. DecisionsOf(report).GetProperty("sessionChanges").EnumerateArray()];

    private static JsonElement[] RemovalsOn(JsonElement report) => [.. DecisionsOf(report).GetProperty("fileRemovals").EnumerateArray()];

    /// <summary>The score of the one result in the record <paramref name="side"/> the change.</summary>
    private static int? ScoreIn(JsonElement change, string side) =>
        Number(Assert.Single(change.GetProperty(side).GetProperty("results").EnumerateArray().ToArray()).GetProperty("result"), "score");

    /// <summary>"8 Complete 2030-01-15 late" for each session, in the order of the answer.</summary>
    private static string[] SessionsIn(JsonElement information) =>
    [
        .. information.GetProperty("sessions").EnumerateArray().Select(
            s => $"{Number(s, "number")} {Text(s, "status")} {Text(s, "heldDate")}{(Is(s, "isEnteredLate") ? " late" : "")}"),
    ];

    private static void AssertHasNoStaffView(JsonElement report)
    {
        Assert.False(Is(report, "canDecide"));
        Assert.All(["decisions", "information"], part => Assert.True(IsNull(report, part), part));
    }
}
