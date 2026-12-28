using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 101: what the guardians are told and read of a published progress report, and that it stays as it was published.</summary>
public sealed class GuardianReportTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Why = "يتقن المهارة في البيت.";
    private static readonly string[] AllOfIt = ["GoalsAndObjectives", "Services", "Progress", "FamilyRole"];

    [Fact]
    public async Task EveryGuardianWithAccess_IsToldInTheAppAndByALinkAlone_AndOpensIt_AndNobodyElseDoes()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        Guid otherChild = await RegisterAsync(r.World.Ahmed, Riyadh, "1800000009");
        await FamilyTests.AddGuardianAsync(r.World.Ahmed, otherChild, new
        {
            parent = FamilyTests.Father("1000000703", "0505550703", "stranger@parents.test"), link = new { relation = "Father", hasAccess = true },
        });
        using HttpClient stranger = await GuardianAsync("0505550703");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));

        // They had a link about the IEP today already: a report is not counted with it.
        await DrainOutboxAsync();
        Assert.NotEmpty(await ToldAsync(father, "iep.to_read"));
        Factory.Console.Clear();
        JsonElement draft = await ReadAsync(TryCommentAsync(r.Huda, await CreateAsync(r.Huda, r.Iep), Letter));
        await DrainOutboxAsync();
        Assert.Empty(SentOutside());

        await ReadAsync(TryPublishAsync(r.Huda, draft));
        await DrainOutboxAsync();
        await DrainOutboxAsync();

        string link = $"/my-children/{r.World.Student}/iep/reports/{Id(draft)}";
        foreach (HttpClient guardian in new[] { father, aunt })
        {
            JsonElement told = Assert.Single(await ToldAsync(guardian, PublishedKey));
            Assert.Equal((link, "guardian"), (Text(told, "link"), Text(told, "portal")));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain(Letter, told.GetRawText(), StringComparison.Ordinal);
            JsonElement unopened = Assert.Single(await ListAsync(guardian, Unopened));
            Assert.Equal((r.World.Student, Id(draft), Today, Today),
                (unopened.GetProperty("studentId").GetGuid(), unopened.GetProperty("reportId").GetGuid(), Text(unopened, "firstDay"), Text(unopened, "lastDay")));
        }

        string[] sent = SentOutside();
        Assert.Equal(2, sent.Length);
        Assert.All(sent, line => Assert.EndsWith($"| مسارة | http://localhost:4200{link}", line.TrimEnd(), StringComparison.Ordinal));
        Assert.Empty(await ToldAsync(stranger, PublishedKey));
        Assert.Empty(await ListAsync(stranger, Unopened));
        foreach (HttpClient other in new[] { stranger, r.Huda, r.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(other, MyReports(r.World.Student)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(other, MyReport(r.World.Student, draft)));
        }

        // Not under another child either.
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(stranger, MyReport(otherChild, draft)));
    }

    [Fact]
    public async Task TheFirstOpening_IsKeptOnceForEachGuardian_AndReadsTheMessage_AndTheStaffOpenItForNobody()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        await DrainOutboxAsync();
        await GetAsync(r.Mohamed, ReportUrl(report));
        Assert.Empty((await GetAsync(r.Huda, ReportUrl(report))).GetProperty("openings").EnumerateArray());

        // Two at once, and once more later.
        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryGetAsync(father, MyReport(r.World.Student, report)), () => TryGetAsync(father, MyReport(r.World.Student, report)));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        JsonElement opening = Assert.Single((await GetAsync(r.Huda, ReportUrl(report))).GetProperty("openings").EnumerateArray().ToArray());
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await GetAsync(father, MyReport(r.World.Student, report));
        await DrainOutboxAsync();

        JsonElement again = Assert.Single((await GetAsync(r.Huda, ReportUrl(report))).GetProperty("openings").EnumerateArray().ToArray());
        Assert.Equal(opening.GetRawText(), again.GetRawText());
        Assert.Single(await HistoryAsync(r.Huda, r.Iep), l => Text(l, "kind") == "ReportOpened");
        Assert.False(IsNull(Assert.Single(await ToldAsync(father, PublishedKey)), "readAt"));
        Assert.Empty(await ListAsync(father, Unopened));
        Assert.True(Is(Assert.Single(await ListAsync(father, MyReports(r.World.Student))), "isOpened"));

        // Each guardian for themselves.
        Assert.True(IsNull(Assert.Single(await ToldAsync(aunt, PublishedKey)), "readAt"));
        Assert.Single(await ListAsync(aunt, Unopened));
        Assert.False(Is(Assert.Single(await ListAsync(aunt, MyReports(r.World.Student))), "isOpened"));
    }

    /// <summary>The staff go on, and what they publish waits until the guardians are let in again.</summary>
    [Fact]
    public async Task WhileTheStudentIsSuspended_NobodyIsTold_AndOnceItIsLiftedTheReportIsThere()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await Suspending.AddBrotherAsync(r.World.Ahmed, Riyadh, r.World.Student, "1800000019");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement first = await PublishAsync(r.Huda, r.Iep);
        await DrainOutboxAsync();
        Assert.True(IsNull(Assert.Single(await ToldAsync(father, PublishedKey)), "readAt"));
        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();
        Factory.Console.Clear();

        JsonElement next = await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created);
        next = await ReadAsync(TryPublishAsync(r.Huda, next));
        await DrainOutboxAsync();

        Assert.Empty(SentOutside());
        Assert.Empty(await ToldAsync(father, UpdatedKey));
        Assert.Empty(await ListAsync(father, Unopened));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(father, MyReports(r.World.Student)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(father, MyReport(r.World.Student, next)));

        await Suspending.LiftAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();

        Assert.Equal(Id(next), Assert.Single(await ListAsync(father, Unopened)).GetProperty("reportId").GetGuid());
        await GetAsync(father, MyReport(r.World.Student, next));
        // What he was told of the version that was replaced meanwhile waits for him no more.
        Assert.False(IsNull(Assert.Single(await ToldAsync(father, PublishedKey)), "readAt"));
        Assert.Empty(await ToldAsync(father, UpdatedKey));
        Assert.Empty(SentOutside());
    }

    /// <summary>What a report says can be long, and the list shows none of it.</summary>
    [Fact]
    public async Task TheListOfReports_DoesNotReadWhatTheySay()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await PublishAsync(r.Huda, r.Iep);

        using QueryCounter queries = new();
        Assert.Single(await ListAsync(father, MyReports(r.World.Student)));

        string[] ofReports = [.. queries.Commands.Where(c => c.Contains("progress_reports", StringComparison.Ordinal))];
        Assert.NotEmpty(ofReports);
        Assert.All(ofReports, c => Assert.DoesNotContain("Snapshot", c, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheLetter_HasWhatTheChildCanDo_WhatIsWorkedOn_AndHome_AndNothingThatIsForTheStaff()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await PractiseAsync(r);
        await ShowAsync(r.Huda, r.Iep, AllOfIt);
        await MeasureAsync(r, Looks, baseline: 0, rule: (1, true));
        await MeasureAsync(r, Answers, baseline: 0, target: 90);
        JsonElement[] sessions = await SessionsAsync(r, 6);
        await HoldEachAsync(r.Mohamed, sessions, Score(Own(r.Iep, Looks), 10), Percent(Own(r.Iep, Answers), 3, 10));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, sessions[2], "Other", "STAFF-TEXT"));
        await StartAndLeaveAsync(r.Mohamed, sessions[3]);
        await ReadAsync(TryPlanAsync(r.Huda, sessions[4], Today));
        await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Says), Why));
        await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Shares), "نبدأ بمهارة أسهل."));

        JsonElement report = await CreateAsync(r.Huda, r.Iep);
        await ReadAsync(TryCommentAsync(r.Huda, report, "أحسن سالم.", Own(r.Iep, Looks)));
        await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, report, Letter))));
        JsonElement letter = await GetAsync(father, MyReport(r.World.Student, report));

        JsonElement content = ContentOf(letter);
        Assert.Equal((Letter, "huda"), (Text(content, "message"), NameOf(letter.GetProperty("supervisor"))));
        JsonElement headline = content.GetProperty("headline");
        Assert.Equal((1, 2), (Number(headline, "masteredInPeriod"), Number(headline, "workingOn")));

        // Looks has met its rule, and no Supervisor confirmed it.
        Assert.Equal("InProgress CloseToMastery 4", StandingIn(letter, Looks));
        Assert.Equal("InProgress JustStarting 1", StandingIn(letter, Answers));
        Assert.Equal("Mastered Mastered 5", StandingIn(letter, Says));
        Assert.Equal("Stopped", StandingIn(letter, Shares));
        Assert.Equal([("Mastered", Today, Why)], ChangesIn(letter, Says));
        Assert.Equal([("Stopped", Today, "نبدأ بمهارة أسهل.")], ChangesIn(letter, Shares));
        JsonElement progress = Skill(letter, Answers).GetProperty("progress");
        Assert.Equal((30m, 90m, "PercentCorrect"), (ValueOf(progress, "now"), NumberOf(progress, "target"), Text(progress, "measurementType")));
        Assert.Equal([(Today, 30m)], progress.GetProperty("points").EnumerateArray().Select(p => (Text(p, "date"), NumberOf(p, "value"))));
        JsonElement home = Assert.Single(content.GetProperty("atHome").EnumerateArray().ToArray());
        Assert.Equal((Looks, "Look at him"), (Text(home.GetProperty("skill"), "en"), Text(home.GetProperty("instruction"), "en")));

        JsonElement line = content.GetProperty("sessions");
        Assert.Equal((5, 2, 1, 1, 1),
            (Number(line, "total"), Number(line, "held"), Number(line, "notHeld"), Number(line, "beingCompleted"), Number(line, "notRecorded")));
        Assert.Equal(("Other", 1), (Text(line.GetProperty("reasons")[0], "reason"), Number(line.GetProperty("reasons")[0], "count")));

        // Every field by its name: a new one fails here until somebody decides that a guardian reads it.
        Assert.Equal(
            "ar atHome baseline beingCompleted changes comment content count date direction discussionId en firstDay from fullName fullNameAr fullNameEn gender headline "
            + "held id iepReopenedOn instruction kind lastDay masteredInPeriod measurementType message name newFinalReportComes notHeld notRecorded now points progress publishedAt reason reasons sessions "
            + "skill skills start status steps student supervisor target term to total unit updatedOn value word workingOn",
            NamesIn(letter));
        Assert.All(
            ["RuleMet", "STAFF-TEXT", "percent\"", "goal", Id(r.Sessions[0]).ToString(), Id(Own(r.Iep, Looks)).ToString(), r.World.MohamedId.ToString()],
            hidden => Assert.DoesNotContain(hidden, letter.GetRawText(), StringComparison.OrdinalIgnoreCase));

        static (string?, string?, string?)[] ChangesIn(JsonElement report, string performance) =>
            [.. Skill(report, performance).GetProperty("changes").EnumerateArray().Select(c => (Text(c, "kind"), Text(c, "date"), Text(c, "reason")))];
    }

    [Fact]
    public async Task APublishedReport_StaysAsItWas_WhateverChanges_AndTheLivePageDoesNot()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await PractiseAsync(r);
        await ShowAsync(r.Huda, r.Iep, AllOfIt);
        await MeasureAsync(r, Looks, baseline: 0);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        string before = await RawAsync();
        string live = await LiveAsync();

        await ReadAsync(TryChangeSessionAsync(r.Huda, await ReadSessionAsync(r.Huda, r.Sessions[0]), Record(Score(Own(r.Iep, Looks), 9))));
        await MeasureAsync(r, Looks, baseline: 1, target: 9);
        await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Answers)));

        // Neither the wording of an approved objective nor the name of a student is changed here by a route of the IEP.
        await Factory.ExecuteAsync("update iep.iep_objectives set \"PerformanceEn\" = 'Other words' where \"Id\" = @id", ("id", Id(Own(r.Iep, Looks))));
        await Factory.ExecuteAsync("update iep.iep_family_practices set \"InstructionEn\" = 'Other instruction' where \"IepId\" = @id", ("id", Id(r.Iep)));
        Assert.Equal(before, await RawAsync());
        Assert.NotEqual(live, await LiveAsync());

        await ShowAsync(r.Huda, r.Iep, "Services");
        Assert.Equal(before, await RawAsync());
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.Equal(before, await RawAsync());

        async Task<string> RawAsync() => (await GetAsync(father, MyReport(r.World.Student, report))).GetRawText();

        async Task<string> LiveAsync() => (await GetAsync(father, $"/api/v1/iep/my-children/{r.World.Student}/ieps")).GetRawText();
    }

    [Fact]
    public async Task WhatASupervisorHidesOnTheIep_IsNotInTheReport_AndTheDraftShowsThat()
    {
        using Recording r = await RecordingAsync();
        await PractiseAsync(r);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryMasterAsync(r.Huda, r.Iep, Own(r.Iep, Looks), Why));
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);

        Assert.Equal("atHome firstDay headline lastDay message sessions skills student", Fields(await WithAsync(AllOfIt)));
        Assert.Equal("firstDay headline lastDay message skills student", Fields(await WithAsync("Progress")));
        Assert.Equal("atHome firstDay lastDay message student", Fields(await WithAsync("FamilyRole")));
        Assert.Equal("firstDay lastDay message sessions student", Fields(await WithAsync("Services")));

        // The goals alone: names under their sections, and no word, number, chart or reason.
        JsonElement content = await WithAsync("GoalsAndObjectives");
        Assert.Equal("firstDay headline lastDay message skills student", Fields(content));
        Assert.All(content.GetProperty("skills").EnumerateArray(), s => Assert.Equal("name status", Fields(s)));
        Assert.DoesNotContain(Why, content.GetRawText(), StringComparison.Ordinal);

        async Task<JsonElement> WithAsync(params string[] parts)
        {
            await ShowAsync(r.Huda, r.Iep, parts);
            return ContentOf(await GetAsync(r.Huda, ReportUrl(draft)));
        }
    }

    [Fact]
    public async Task AReportOfEarlierDays_SaysWhatWasTrueThen_AndOneThatHoldsTheChange_SaysWhatChanged()
    {
        using Recording r = await RecordingAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress");
        await MeasureAsync(r, Looks, baseline: 0);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], RecordOf(Wednesday, 45, null, null, Score(Own(r.Iep, Looks), 7))));
        await ReadAsync(TryEditObjectiveAsync(huda, r.Iep, Own(await OnlyIepAsync(huda, r.World.Student), Looks), v => v["target"] = 8));
        await ReadAsync(TryMasterAsync(huda, r.Iep, Own(r.Iep, Looks), Why));

        JsonElement earlier = await CreateAsync(huda, r.Iep);
        JsonElement progress = Skill(earlier, Looks).GetProperty("progress");
        Assert.Equal(("InProgress Progressing 2", 5m, 10m, 1), (
            StandingIn(earlier, Looks), ValueOf(progress, "now"), NumberOf(progress, "target"), progress.GetProperty("points").GetArrayLength()));
        Assert.Empty(Skill(earlier, Looks).GetProperty("changes").EnumerateArray());
        Assert.Equal(0, Number(ContentOf(earlier).GetProperty("headline"), "masteredInPeriod"));

        JsonElement both = await CreateAsync(huda, r.Iep, Today, Wednesday);
        progress = Skill(both, Looks).GetProperty("progress");
        Assert.Equal(("Mastered Mastered 5", 5m, 7m, 8m), (
            StandingIn(both, Looks), ValueOf(progress, "start"), ValueOf(progress, "now"), NumberOf(progress, "target")));
        JsonElement[] changes = [.. Skill(both, Looks).GetProperty("changes").EnumerateArray()];
        Assert.Equal(["TargetChanged", "Mastered"], changes.Select(c => Text(c, "kind")!));
        Assert.Equal((Wednesday, 10m, 8m), (Text(changes[0], "date"), NumberOf(changes[0], "from"), NumberOf(changes[0], "to")));
        Assert.Equal([TargetReason, Why], changes.Select(c => Text(c, "reason")!));

        // Of Wednesday alone, the start is what came before it.
        progress = Skill(await CreateAsync(huda, r.Iep, Wednesday, Wednesday), Looks).GetProperty("progress");
        Assert.Equal((5m, Today), (ValueOf(progress, "start"), Text(progress.GetProperty("start"), "date")));
    }

    [Fact]
    public async Task EachChangeOfATarget_HasItsOwnReason_AndAPublishedReportKeepsThem()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5));
        JsonElement iep = await ReadAsync(TryEditObjectiveAsync(r.Mohamed, r.Iep, Own(r.Iep, Looks), v => v["target"] = 8, "الهدف بعيد الآن."));
        await ReadAsync(TryEditObjectiveAsync(r.Huda, iep, Own(iep, Looks), v => v["target"] = 9, "تحسّن هذا الأسبوع."));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);

        (decimal?, decimal?, string?)[] both = [(10, 8, "الهدف بعيد الآن."), (8, 9, "تحسّن هذا الأسبوع.")];
        Assert.Equal(both, TargetsIn(await GetAsync(father, MyReport(r.World.Student, report))));

        // As a change from before a reason was asked for: a new report has none for it, and the published one is as it was.
        await Factory.ExecuteAsync(
            """
            update iep.iep_history set "Changes" = jsonb_path_query_array("Changes", '$[*] ? (@.field != "reason")')
            where "IepId" = @iep and "Changes" @> '[{"field": "target"}]' and "Changes"::text like '%الهدف بعيد الآن.%'
            """, ("iep", Id(r.Iep)));
        Assert.Equal([(10, 8, null), both[1]], TargetsIn(await CreateAsync(r.Huda, r.Iep)));
        Assert.Equal(both, TargetsIn(await GetAsync(father, MyReport(r.World.Student, report))));

        static (decimal?, decimal?, string?)[] TargetsIn(JsonElement report) =>
        [
            .. Skill(report, Looks).GetProperty("changes").EnumerateArray().Where(c => Text(c, "kind") == "TargetChanged")
                .Select(c => (NumberOf(c, "from"), NumberOf(c, "to"), c.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() : null)),
        ];
    }

    [Fact]
    public async Task AReportOfEarlierDays_HasTheBaselineWithItsDay_AndTheMinimumOfAttempts_OfThen()
    {
        using Recording r = await RecordingAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress");
        await MeasureAsync(r, Answers, baseline: 0, minimumAttempts: 5);
        await HoldEachAsync(r.Mohamed, r.Sessions, Percent(Own(r.Iep, Answers), 8, 10));
        string before = Skill(await CreateAsync(r.Huda, r.Iep), Answers).GetRawText();
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        JsonElement iep = await OnlyIepAsync(huda, r.World.Student);
        iep = await ReadAsync(TryCorrectBaselineAsync(huda, iep, Own(iep, Answers), 20, Wednesday));

        // Only its day is another one: that has no mark on the chart.
        iep = await ReadAsync(TryCorrectBaselineAsync(huda, iep, Own(iep, Answers), 20, Today));
        await ReadAsync(TryEditObjectiveAsync(huda, iep, Own(iep, Answers), v => (v["trials"], v["minimumAttempts"]) = (20, 20)));

        JsonElement earlier = await CreateAsync(huda, r.Iep);

        Assert.Equal("InProgress CloseToMastery 4", StandingIn(earlier, Answers));
        Assert.Equal(before, Skill(earlier, Answers).GetRawText());
        JsonElement baseline = Skill(await CreateAsync(huda, r.Iep, Today, Wednesday), Answers).GetProperty("progress").GetProperty("baseline");
        Assert.Equal((20m, Today), (NumberOf(baseline, "value"), Text(baseline, "date")));
    }

    /// <summary>The guardian asked while another request held the lock of the student's IEPs.</summary>
    [Fact]
    public async Task WhoLosesTheReportWhileTheyOpenIt_FindsNone()
    {
        using Recording r = await RecordingAsync();
        using HttpClient father = await FatherAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);

        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, OpenAfterAsync(
            "update students.student_guardians set \"HasAccess\" = false where \"StudentId\" = @student"));
        await Factory.ExecuteAsync("update students.student_guardians set \"HasAccess\" = true where \"StudentId\" = @student", ("student", r.World.Student));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, OpenAfterAsync(
            "delete from iep.progress_reports where \"IepId\" in (select \"Id\" from iep.ieps where \"StudentId\" = @student)"));

        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.report_openings"));

        Task<HttpResponseMessage> OpenAfterAsync(string change) =>
            AfterAnotherChangeAsync(r.World, change, () => TryGetAsync(father, MyReport(r.World.Student, report)));
    }

    [Fact]
    public async Task AFollowUpCheckInThePeriod_IsHolding_OrWorkedOnAgainOnceItIsReopened()
    {
        using Recording r = await RecordingAsync();
        await ShowAsync(r.Huda, r.Iep, "Progress");
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "settings", SettingsWith(r.Iep, s => s["followUpCheckDays"] = 1)));
        await MasterAsync(r, Looks);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], RecordOf(Wednesday, 45, null, null, Score(Own(r.Iep, Looks), 10))));

        JsonElement draft = await CreateAsync(huda, r.Iep, Today, Wednesday);
        Assert.Equal("Holding", Text(Skill(draft, Looks).GetProperty("progress"), "followUpCheck"));

        await ReadAsync(TryReopenObjectiveAsync(huda, r.Iep, Own(r.Iep, Looks)));
        draft = await GetAsync(huda, ReportUrl(draft));
        Assert.Equal(("WorkedOnAgain", "InProgress"), (Text(Skill(draft, Looks).GetProperty("progress"), "followUpCheck"), Text(Skill(draft, Looks), "status")));
    }

    private static string Fields(JsonElement element) => string.Join(' ', element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    /// <summary>The names of all fields at any depth, each once.</summary>
    private static string NamesIn(JsonElement element)
    {
        SortedSet<string> names = new(StringComparer.Ordinal);
        Collect(element);
        return string.Join(' ', names);

        void Collect(JsonElement of)
        {
            if (of.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in of.EnumerateObject())
                {
                    names.Add(property.Name);
                    Collect(property.Value);
                }
            }
            else if (of.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in of.EnumerateArray())
                {
                    Collect(item);
                }
            }
        }
    }
}
