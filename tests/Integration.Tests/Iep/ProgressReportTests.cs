using System.Net;
using System.Text.Json;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 101: a Supervisor makes a Draft of a progress report, writes on it, and publishes or discards it. What a guardian reads is in
/// <see cref="GuardianReportTests"/>, and how a skill stood on an earlier day, case by case, in the unit tests.</summary>
public sealed class ProgressReportTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string NoSession = "iep.reports.no_session";
    private const string PeriodOutside = "iep.reports.period_outside";
    private const string NotTheirs = "iep.reports.note_not_yours";
    private const string Secret = "TEAM-ONLY";

    [Fact]
    public async Task ASupervisorAndTheHeadSupervisor_MakeADraft_WithTheNumbersFilledIn_AndNobodyElseDoes()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient father = await FatherAsync();
        await ShowAsync(r.Huda, r.Iep, "GoalsAndObjectives", "Services", "Progress");
        await MeasureAsync(r, Looks, baseline: 0);
        await AssertRefusedAsync(HttpStatusCode.Conflict, NoSession, TryCreateAsync(r.Huda, r.Iep));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6), Score(Own(r.Iep, Looks), 8));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[2], "SchoolClosed"));

        JsonElement draft = await CreateAsync(r.Huda, r.Iep);

        Assert.Equal(("Draft", true, true), (Text(draft, "status"), Is(draft, "canEdit"), Is(draft, "isShownToGuardians")));
        Assert.Equal("InProgress Progressing 3", StandingIn(draft, Looks)); // 7 of 10
        JsonElement progress = Skill(draft, Looks).GetProperty("progress");
        Assert.Equal((6m, 8m, 10m, 0m), (ValueOf(progress, "start"), ValueOf(progress, "now"), NumberOf(progress, "target"), ValueOf(progress, "baseline")));
        Assert.Equal("NotStarted", StandingIn(draft, Says));
        JsonElement line = ContentOf(draft).GetProperty("sessions");
        Assert.Equal((3, 2, 1), (Number(line, "total"), Number(line, "held"), Number(line, "notHeld")));

        // Another one for the same IEP, by the Head Supervisor.
        await CreateAsync(r.World.Layla, r.Iep);
        foreach (HttpClient reader in new[] { r.Mohamed, sara, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryCreateAsync(reader, r.Iep));
        }

        foreach (HttpClient outsider in new[] { r.World.Omar, father })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryCreateAsync(outsider, r.Iep));
        }
    }

    [Fact]
    public async Task ThePeriod_IsWithinTheDaysOfTheIep_AndACompletedIepHasReportsToo_ButNotACancelledOne()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));

        await AssertInvalidAsync(TryCreateAsync(r.Huda, r.Iep, null, null), "firstDay", "lastDay");
        await AssertInvalidAsync(TryCreateAsync(r.Huda, r.Iep, Wednesday, Today), "lastDay");
        foreach ((string first, string last) in new[] { ("2030-01-14", Today), (Today, Wednesday) })
        {
            JsonElement refused = await ReadAsync(TryCreateAsync(r.Huda, r.Iep, first, last), HttpStatusCode.BadRequest);
            Assert.Equal((PeriodOutside, Today, Today), (Text(refused, "code"), Text(refused, "firstDay"), Text(refused, "lastDay")));
        }

        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        await PublishAsync(r.Huda, r.Iep);

        await SetStatusAsync(Id(r.Iep), "Cancelled");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.reports.active_or_completed_only", TryCreateAsync(r.Huda, r.Iep));
    }

    [Fact]
    public async Task ADraft_WaitsForTheSupervisors_AndOnlyTheyAndTheCareTeamKnowOfIt_UntilItIsDiscardedAndAfter()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient father = await FatherAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            JsonElement waiting = Assert.Single(await ListAsync(supervisor, ToPublish));
            Assert.Equal((Id(draft), Id(r.Iep), Today), (waiting.GetProperty("reportId").GetGuid(), waiting.GetProperty("iepId").GetGuid(), Text(waiting, "lastDay")));
        }

        foreach (HttpClient other in new[] { r.World.Omar, r.Mohamed, sara, r.World.Ahmed, father })
        {
            Assert.Empty(await ListAsync(other, ToPublish));
        }

        await AssertKnownToTheTeamOnlyAsync("Draft", "ReportCreated");
        await AssertInvalidAsync(TryDiscardAsync(r.Huda, draft, " "), "reason");
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryDiscardAsync(r.Mohamed, draft, "لا داعي."));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryDiscardAsync(sara, draft, "لا داعي."));

        JsonElement discarded = await ReadAsync(TryDiscardAsync(r.Huda, draft, "لا داعي."));

        Assert.Equal(("Discarded", "لا داعي.", "huda"),
            (Text(discarded, "status"), Text(discarded.GetProperty("discarded"), "reason"), NameOf(discarded.GetProperty("discarded").GetProperty("by"))));
        Assert.Empty(await ListAsync(r.Huda, ToPublish));
        await AssertKnownToTheTeamOnlyAsync("Discarded", "ReportDiscarded");
        JsonElement told = (await HistoryAsync(r.Mohamed, r.Iep))[0];
        Assert.Equal([("reportPeriod", null, $"{Today}/{Today}"), ("reason", null, "لا داعي.")], ChangesOf(told));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryPublishAsync(r.Huda, draft));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryCommentAsync(r.Huda, draft, Letter));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryDiscardAsync(r.Huda, draft, "مرة أخرى."));

        // Nobody was told of any of it.
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(father, PublishedKey));

        async Task AssertKnownToTheTeamOnlyAsync(string status, string kind)
        {
            foreach (HttpClient reader in new[] { r.Huda, r.World.Layla, r.Mohamed, r.Rami })
            {
                Assert.Equal(status, Text(await GetAsync(reader, ReportUrl(draft)), "status"));
                Assert.Equal(status, Text(Assert.Single(await ListAsync(reader, ReportsOf(r.Iep))), "status"));
                Assert.Equal(kind, Text((await HistoryAsync(reader, r.Iep))[0], "kind"));
            }

            foreach (HttpClient reader in new[] { sara, r.World.Ahmed })
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(reader, ReportUrl(draft)));
                Assert.Empty(await ListAsync(reader, ReportsOf(r.Iep)));
                Assert.DoesNotContain(await HistoryAsync(reader, r.Iep), l => Text(l, "kind")!.StartsWith("Report", StringComparison.Ordinal));
            }

            foreach (HttpClient outsider in new[] { r.World.Omar, father })
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(outsider, ReportUrl(draft)));
                await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryGetAsync(outsider, ReportsOf(r.Iep)));
            }

            Assert.Empty(await ListAsync(father, MyReports(r.World.Student)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(father, MyReport(r.World.Student, draft)));
        }
    }

    [Fact]
    public async Task ANote_IsOfWhoIsResponsible_OrASupervisor_AndTheCommentsAreOfTheSupervisorsAlone()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient father = await FatherAsync();
        await ShowAsync(r.Huda, r.Iep, "GoalsAndObjectives", "Progress");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        (JsonElement looks, JsonElement shares) = (Own(r.Iep, Looks), Own(r.Iep, Shares));

        JsonElement read = await ReadAsync(TryNoteAsync(r.Mohamed, draft, looks, $" {Secret} "));
        Assert.Equal((Secret, r.World.MohamedId), (Text(NoteIn(read, Looks), "text"), Id(NoteIn(read, Looks).GetProperty("by"))));
        Assert.Equal((true, false, false),
            (Is(ObjectiveIn(read, Looks), "canNote"), Is(ObjectiveIn(read, Shares), "canNote"), Is(read, "canEdit")));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotTheirs, TryNoteAsync(r.Mohamed, draft, shares, Secret));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryNoteAsync(sara, draft, looks, Secret));
        await ReadAsync(TryNoteAsync(r.Rami, draft, shares, Secret));
        await ReadAsync(TryNoteAsync(r.World.Layla, draft, shares, "LAYLA"));

        // Emptying it leaves it in the history, with who did.
        read = await ReadAsync(TryNoteAsync(r.Huda, draft, shares, " "));
        Assert.True(IsNull(ObjectiveIn(read, Shares), "note"));
        JsonElement told = (await HistoryAsync(r.Mohamed, r.Iep))[0];
        Assert.Equal(("ReportNoteChanged", "huda"), (Text(told, "kind"), NameOf(told.GetProperty("by"))));
        Assert.Equal([("reportPeriod", null, $"{Today}/{Today}"), ("note", "LAYLA", null)], ChangesOf(told));

        foreach (JsonElement? about in new JsonElement?[] { null, looks })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryCommentAsync(r.Mohamed, draft, "تعليق", about));
            await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryCommentAsync(sara, draft, "تعليق", about));
            await AssertInvalidAsync(TryCommentAsync(r.Huda, draft, new string('a', 2001), about), "text");
        }

        // Of two who write over the same version the second one is refused.
        await ReadAsync(TryCommentAsync(r.Huda, draft, "أحسن سالم.", looks, Version(read)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryNoteAsync(r.Mohamed, draft, looks, "متأخر", Version(read)));

        // Who may not write it learns nothing of the version, nor below that the report is no Draft any more.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotTheirs, TryNoteAsync(r.Mohamed, draft, shares, "متأخر", Version(read)));
        read = await ReadAsync(TryCommentAsync(r.World.Layla, draft, Letter));
        await ReadAsync(TryPublishAsync(r.Huda, read));

        JsonElement published = await GetAsync(father, MyReport(r.World.Student, draft));
        Assert.Equal((Letter, "أحسن سالم."), (Text(ContentOf(published), "message"), Text(Skill(published, Looks), "comment")));
        Assert.DoesNotContain(Secret, published.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(Secret, Text(NoteIn(await GetAsync(sara, ReportUrl(draft)), Looks), "text"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryNoteAsync(r.Mohamed, draft, looks, "متأخر"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotTheirs, TryNoteAsync(r.Mohamed, draft, shares, "متأخر"));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryNoteAsync(sara, draft, looks, "متأخر"));

        static JsonElement NoteIn(JsonElement report, string performance) => ObjectiveIn(report, performance).GetProperty("note");
    }

    [Fact]
    public async Task AnObjectiveThatTheReportLeavesOut_TakesNoCommentAndNoNote()
    {
        using Recording r = await RecordingAsync();
        JsonElement shares = Own(r.Iep, Shares);
        await ReadAsync(TryStopAsync(r.Huda, r.Iep, shares));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], RecordOf(Wednesday, 45, null, null, Score(Own(r.Iep, Looks), 7))));
        JsonElement draft = await CreateAsync(huda, r.Iep, Wednesday, Wednesday);
        Assert.DoesNotContain(draft.GetProperty("objectives").EnumerateArray(), o => o.GetProperty("objectiveId").GetGuid() == Id(shares));

        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found", TryCommentAsync(huda, draft, "تعليق", shares));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found", TryNoteAsync(huda, draft, shares, Secret));

        Assert.Equal(Version(draft), Version(await GetAsync(huda, ReportUrl(draft))));
        Assert.Equal("ReportCreated", Text((await HistoryAsync(huda, r.Iep))[0], "kind"));
        await ReadAsync(TryNoteAsync(huda, draft, Own(r.Iep, Looks), Secret));
    }

    [Fact]
    public async Task ASessionThatNobodyRecorded_StaysInTheSessionsLine_WhenTheIepEnds()
    {
        using Recording r = await RecordingAsync();
        await ShowAsync(r.Huda, r.Iep, "Services");
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Today), (3, Wednesday));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        JsonElement before = ContentOf(draft).GetProperty("sessions");
        Assert.Equal((2, 1, 1), (Number(before, "total"), Number(before, "held"), Number(before, "notRecorded")));

        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));

        Assert.Equal(before.GetRawText(), ContentOf(await GetAsync(r.Huda, ReportUrl(draft))).GetProperty("sessions").GetRawText());
    }

    [Fact]
    public async Task ASupervisorPublishesWhatTheyRead_WithAMessage_AndNobodyElsePublishes()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ShowAsync(r.Huda, r.Iep, "Progress");
        JsonElement read = await CreateAsync(r.Huda, r.Iep);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.reports.comment_needed", TryPublishAsync(r.Huda, read));
        read = await ReadAsync(TryCommentAsync(r.Huda, read, Letter));

        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPublishAsync(r.Mohamed, read));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryPublishAsync(sara, read));

        // A session changed since. The version of the report is the same.
        JsonElement session = await ReadSessionAsync(r.Huda, r.Sessions[0]);
        await ReadAsync(TryChangeSessionAsync(r.Huda, session, Record(Score(Own(r.Iep, Looks), 9))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, ContentChanged, TryPublishAsync(r.Huda, read, Version(read)));

        // The guardians see nothing of the IEP.
        await ShowAsync(r.Huda, r.Iep);
        read = await GetAsync(r.Huda, ReportUrl(read));
        Assert.False(Is(read, "isShownToGuardians"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.reports.not_shown", TryPublishAsync(r.Huda, read));

        await ShowAsync(r.Huda, r.Iep, "Progress");
        read = await GetAsync(r.Huda, ReportUrl(read));
        HttpResponseMessage[] answers = await InTurnAsync(r.World, () => TryPublishAsync(r.Huda, read), () => TryPublishAsync(r.World.Layla, read));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode));
        foreach (HttpClient reader in new[] { r.Huda, r.World.Layla, r.Mohamed, r.Rami, sara, coordinator, r.World.Ahmed })
        {
            JsonElement published = await GetAsync(reader, ReportUrl(read));
            Assert.Equal(("Published", "huda", false), (Text(published, "status"), NameOf(published.GetProperty("published").GetProperty("by")), Is(published, "canEdit")));
            Assert.Equal(ContentOf(read).GetRawText(), ContentOf(published).GetRawText());
            Assert.Equal("ReportPublished", Text((await HistoryAsync(reader, r.Iep))[0], "kind"));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(r.World.Omar, ReportUrl(read)));
        Assert.Empty(await ListAsync(r.Huda, ToPublish));
    }

    [Fact]
    public async Task TheDatabase_KeepsAStateWithItsFields()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        Guid draft = Id(await CreateAsync(r.Huda, r.Iep));

        foreach ((string change, string constraint) in new[]
        {
            ("\"Status\" = 'Published'", "ck_progress_reports_published"), ("\"PublishedAt\" = now()", "ck_progress_reports_published"),
            ("\"Status\" = 'Discarded'", "ck_progress_reports_discarded"), ("\"LastDay\" = date '2030-01-14'", "ck_progress_reports_period"),
            ("\"ReplacedAt\" = now()", "ck_progress_reports_replaced"), ("\"WithdrawReason\" = 'x'", "ck_progress_reports_withdrawn"),
            ("\"DiscardCode\" = 'IepReopened'", "ck_progress_reports_discarded"), ("\"Kind\" = 'Term'", "ck_progress_reports_term"),
            ("\"VersionNumber\" = 2", "ck_progress_reports_version"), ("\"IepReopeningReason\" = 'x'", "ck_progress_reports_iep_reopened"),
        })
        {
            Npgsql.PostgresException refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => Factory.ExecuteAsync($"update iep.progress_reports set {change} where \"Id\" = @id", ("id", draft)));
            Assert.Equal(constraint, refused.ConstraintName);
        }
    }
}
