using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>The live view of one branch's special education students. Huda is the Supervisor in Riyadh and Omar the one in Jeddah, Layla is the Head Supervisor, Sara
/// manages Riyadh and Ahmed is the Organization Administrator. What waits is tested in <see cref="AttentionListTests"/>, and which row a student gets in the unit
/// tests of the rows.</summary>
public sealed class BranchOverviewTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Overview = "/api/v1/iep/overview";
    private const string Branches = $"{Overview}/branches";
    private const string NotForRole = "iep.overview.not_for_role";
    private const string OutOfReach = "common.not_found";

    // ---- who opens it

    [Fact]
    public async Task TheSupervisorsDecideInTheirBranches_ManagersAndCoordinatorsReadTheirs_AndTheOrganizationAdministratorReadsAll()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);

        foreach ((HttpClient client, bool decides) in new[]
        {
            (r.Huda, true), (r.World.Layla, true), (sara, false), (coordinator, false), (r.World.Ahmed, false),
        })
        {
            JsonElement overview = await OverviewAsync(client);
            Assert.Equal((decides, 0, 1), (Is(overview, "canDecide"), Count(overview, "waitingForDecision"), Count(overview, "worthALook")));
            JsonElement row = Assert.Single(Rows(overview, "looks"));
            Assert.Equal(r.World.Student, Id(row.GetProperty("student")));

            // Who only reads has no button, so nothing to act on.
            Assert.Equal(!decides, IsNull(row.GetProperty("reason"), "subjectId"));
            Assert.Equal(decides, Is(await OpenedAsync(client, r.World.Student), "canDecide"));
        }

        foreach (HttpClient all in new[] { r.World.Layla, r.World.Ahmed })
        {
            Assert.Equal(0, Count(await OverviewAsync(all, Jeddah), "worthALook"));
        }

        foreach (HttpClient ofRiyadh in new[] { r.Huda, sara, coordinator })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, OutOfReach, TryGetAsync(ofRiyadh, OverviewUrl(Jeddah)));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, OutOfReach, TryGetAsync(r.World.Omar, OverviewUrl(Riyadh)));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(r.World.Omar, StudentUrl(r.World.Student)));
    }

    [Fact]
    public async Task ThePlatformAdministrator_AdministrativeStaff_CareTeamMembers_AndGuardians_AreRefusedOnEveryRoute()
    {
        using Recording r = await RecordingAsync();
        using HttpClient platform = await Factory.SignInAsAdminAsync();
        using HttpClient office = await StaffAsync(r.World.Ahmed, "office", "administrative_staff", Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        foreach (HttpClient client in new[] { platform, office, r.Mohamed, r.Rami, guardian })
        {
            foreach (string url in new[]
            {
                OverviewUrl(Riyadh), Branches, $"{Overview}/nothing-waits?branchId={Riyadh}", $"{Overview}/search?search=1", StudentUrl(r.World.Student),
            })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, NotForRole, TryGetAsync(client, url));
            }
        }
    }

    [Fact]
    public async Task ADeactivatedBranch_IsOutOfReachOfEverybody()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        foreach (HttpClient client in new[] { r.Huda, sara, r.World.Layla, r.World.Ahmed })
        {
            client.WorkIn(null);
        }

        await SendAsync(r.World.Ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        // Its own Supervisor and manager too. Ahmed still manages the branch itself.
        foreach (HttpClient client in new[] { r.Huda, sara, r.World.Layla, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, OutOfReach, TryGetAsync(client, OverviewUrl(Riyadh)));
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(client, StudentUrl(r.World.Student)));
            Assert.DoesNotContain(Riyadh, (await ListAsync(client, Branches)).Select(b => b.GetProperty("branchId").GetGuid()));
        }
    }

    [Fact]
    public async Task ItGoesByTheRoleInEachBranch_AndWithTheStudentWhoMoves()
    {
        using Recording r = await RecordingAsync();
        await CreateUserAsync(r.World.Ahmed, "reem", Supervisor, Riyadh, Jeddah);
        Guid manal = await CreateUserAsync(r.World.Ahmed, "manal", Supervisor, Riyadh);
        Assert.True((await AssignAsync(r.World.Ahmed, manal, await Factory.RoleIdAsync(AcademicCoordinator), Jeddah)).IsSuccessStatusCode);
        using HttpClient ofBoth = await SignInNewUserAsync("reem", Riyadh);
        using HttpClient ofTwoRoles = await SignInNewUserAsync("manal", Riyadh);

        Assert.Equal([(Riyadh, true, 1), (Jeddah, true, 0)], await LinesAsync(ofBoth));
        Assert.Equal([(Riyadh, true, 1), (Jeddah, false, 0)], await LinesAsync(ofTwoRoles));
        Assert.Equal((true, false), (Is(await OverviewAsync(ofTwoRoles), "canDecide"), Is(await OverviewAsync(ofTwoRoles, Jeddah), "canDecide")));
        Assert.True(Is(await OpenedAsync(ofTwoRoles, r.World.Student), "canDecide"));

        await MoveBranchAsync(r.World);

        Assert.Equal([(Riyadh, true, 0), (Jeddah, false, 1)], await LinesAsync(ofTwoRoles));
        Assert.False(Is(await OpenedAsync(ofTwoRoles, r.World.Student), "canDecide"));
        // Who gives the sessions did not move, so somebody has to be set in their place: a decision, before the end of the IEP that is worth a look.
        JsonElement moved = await OverviewAsync(r.World.Omar, Jeddah);
        Assert.Equal((1, 0), (Count(moved, "waitingForDecision"), Count(moved, "worthALook")));
        Assert.Equal("ToReassign", Text(Assert.Single(Rows(moved, "decisions")).GetProperty("reason"), "kind"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(r.Huda, StudentUrl(r.World.Student)));

        async Task<(Guid, bool, int)[]> LinesAsync(HttpClient client) =>
        [
            .. (await ListAsync(client, Branches)).Select(b => (Branch: b.GetProperty("branchId").GetGuid(), Is(b, "canDecide"), Count(b, "students")))
                .OrderByDescending(b => b.Branch == Riyadh),
        ];
    }

    // ---- the rows and the numbers

    [Fact]
    public async Task WhenTheLastDecisionIsTaken_TheCountDropsByOne_AndTheStudentMovesToTheListBelow()
    {
        using Recording r = await LongRecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 10));
        MoveToDate(Thursday, 10);
        using HttpClient huda = await LaterAsync("huda");

        JsonElement before = await OverviewAsync(huda);
        Assert.Equal((1, 0, 0), (Count(before, "waitingForDecision"), Count(before, "worthALook"), Count(before, "nothingWaits")));
        JsonElement row = Assert.Single(Rows(before, "decisions"));
        JsonElement reason = row.GetProperty("reason");
        Assert.Equal(("RuleMet", 2, Looks), (Text(reason, "kind"), Count(reason, "waitingDays"), Text(reason.GetProperty("objective"), "en")));
        Assert.Empty(await NothingWaitsAsync(huda));

        await ReadAsync(TryMasterAsync(huda, r.Iep, Own(r.Iep, Looks)));

        JsonElement after = await OverviewAsync(huda);
        Assert.Equal((0, 0, 1), (Count(after, "waitingForDecision"), Count(after, "worthALook"), Count(after, "nothingWaits")));
        Assert.Empty(Rows(after, "decisions"));
        Assert.Equal([r.World.Student], (await NothingWaitsAsync(huda)).Select(Id));
        Assert.Empty((await OpenedAsync(huda, r.World.Student)).GetProperty("decisions").EnumerateArray());
    }

    /// <summary>The IEP of Salem is worth a look since Tuesday, a rule of theirs is met since Wednesday, and their report waits since Thursday.</summary>
    [Fact]
    public async Task TheStudentWhoWaitsLongestComesFirst_AndTheirRowShowsTheDecisionThatWaitedLongest()
    {
        using Recording r = await RecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        Guid referredFirst = await RegisterAsync(r.World.Ahmed, Riyadh, "1800000003");
        Guid referredLast = await RegisterAsync(r.World.Ahmed, Riyadh, "1800000002");
        await ReferAsync(r.World, referredFirst);

        MoveToDate(Wednesday, 10);
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], RecordOf(Wednesday, 45, null, null, Score(Own(r.Iep, Looks), 10))));

        MoveToDate(Thursday, 10);
        using HttpClient huda = await LaterAsync("huda");
        await CreateAsync(huda, r.Iep, Today, Wednesday);
        await SendAsync(
            huda, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = referredLast, report = "لا يتابع الدرس." }, HttpStatusCode.Created);

        JsonElement overview = await OverviewAsync(huda);

        Assert.Equal(
            [(referredFirst, "Referral", 2), (r.World.Student, "RuleMet", 1), (referredLast, "Referral", 0)],
            Rows(overview, "decisions").Select(row =>
                (Id(row.GetProperty("student")), Text(row.GetProperty("reason"), "kind"), Count(row.GetProperty("reason"), "waitingDays"))));
        Assert.Empty(Rows(overview, "looks"));
        Assert.Contains("IepEnding", (await OpenedAsync(huda, r.World.Student)).GetProperty("looks").EnumerateArray().Select(l => Text(l, "kind")));
    }

    [Fact]
    public async Task AKind_NarrowsTheRows_AndLeavesTheNumbers_AndAnUnknownOneIsRefused()
    {
        using Recording r = await LongRecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 10));
        await CreateAsync(r.Huda, r.Iep);

        JsonElement all = await OverviewAsync(r.Huda);
        Assert.Equal(["Mastery 1", "Reports 1"], KindsOf(all));
        JsonElement reports = await GetAsync(r.Huda, $"{OverviewUrl(Riyadh)}&kind=Reports");
        Assert.Equal("ReportToPublish", Text(Assert.Single(Rows(reports, "decisions")).GetProperty("reason"), "kind"));
        Assert.Equal((1, "Mastery 1"), (Count(reports, "waitingForDecision"), KindsOf(reports)[0]));
        Assert.Empty(Rows(await GetAsync(r.Huda, $"{OverviewUrl(Riyadh)}&kind=Dates"), "decisions"));

        await AssertInvalidAsync(TryGetAsync(r.Huda, $"{OverviewUrl(Riyadh)}&kind=Urgent"), "kind");
        await AssertInvalidAsync(TryGetAsync(r.Huda, Overview), "branchId");
    }

    [Fact]
    public async Task TheNumbersOfTheBranches_AreForWhoOpensThem_TheOneWithTheMostWaitingFirst()
    {
        using Recording r = await LongRecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 5));
        await CreateAsync(r.Huda, r.Iep);
        MoveToDate(Thursday, 10);
        using HttpClient layla = await LaterAsync("layla");
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient omar = await Factory.SignInAsync("omar@masara.test", NewPassword, Jeddah);

        // By its code Riyadh would come last.
        foreach (HttpClient all in new[] { layla, ahmed })
        {
            JsonElement[] lines = await ListAsync(all, Branches);
            Assert.Equal(3, lines.Length);
            Assert.Equal((Riyadh, 1, 1, 2, 0), LineOf(lines[0]));
            Assert.All(lines[1..], l => Assert.Equal((0, 0, true), (Count(l, "students"), Count(l, "waitingForDecision"), IsNull(l, "longestWaitDays"))));
        }

        Assert.Equal((Riyadh, 1, 1, 2, 0), LineOf(Assert.Single(await ListAsync(sara, Branches))));
        Assert.Equal(Jeddah, Assert.Single(await ListAsync(omar, Branches)).GetProperty("branchId").GetGuid());

        static (Guid, int, int, int, int) LineOf(JsonElement line) => (
            line.GetProperty("branchId").GetGuid(), Count(line, "students"), Count(line, "waitingForDecision"), Count(line, "longestWaitDays"),
            Count(line, "overdueConversations"));
    }

    // ---- who is a special education student

    [Fact]
    public async Task FromTheReferralOn_AStudentIsOne_UntilTheDiagnosisSaysNotEligible_AndWhoWasNeverReferredIsNone()
    {
        using SectionWorld w = await TuesdayAsync();
        await RegisterAsync(w.Ahmed, Riyadh, "1800000003");
        Guid referred = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        Assert.Equal(1, await StudentsAsync(w.Huda));
        await ReferAsync(w, referred);
        Assert.Equal(2, await StudentsAsync(w.Huda));

        // Nothing waits about a diagnosis that is under way, and the student is there.
        Assert.Equal([w.Student], (await NothingWaitsAsync(w.Huda)).Select(Id));

        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, "NotEligible");
        await DrainOutboxAsync();

        Assert.Equal(1, await StudentsAsync(w.Huda));
        Assert.Empty(await NothingWaitsAsync(w.Huda));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(w.Huda, StudentUrl(w.Student)));
    }

    [Fact]
    public async Task ADeletedDraft_KeepsNobodyThere_AfterNotEligible_UntilANewReferral()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement draft = await DraftAsync(w);
        JsonElement again = await SendAsync(
            w.Huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() }, HttpStatusCode.Created);
        await ApproveAgainAsync(w.Huda, Id(again), w.World.Catalog.Developmental, "NotEligible");
        await DrainOutboxAsync();
        Assert.Equal("DraftIep", Text(Assert.Single(Rows(await OverviewAsync(w.Huda), "decisions")).GetProperty("reason"), "kind"));

        using (HttpResponseMessage deleted = await TryDeleteDraftAsync(w.Huda, draft))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.Equal(0, await StudentsAsync(w.Huda));
        await ReferAsync(w, w.Student);
        Assert.Equal(1, await StudentsAsync(w.Huda));
        Assert.Equal("Referral", Text(Assert.Single(Rows(await OverviewAsync(w.Huda), "decisions")).GetProperty("reason"), "kind"));
    }

    [Fact]
    public async Task UnderObservation_IsOne_AlsoWithoutAnythingThatWaits()
    {
        using SectionWorld w = await TuesdayAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, "UnderObservation", reviewDate: InDays(30));
        await DrainOutboxAsync();

        Assert.Equal([w.Student], (await NothingWaitsAsync(w.Huda)).Select(Id));
        Assert.True(IsNull(await OpenedAsync(w.Huda, w.Student), "iep"));
    }

    [Fact]
    public async Task WhoLeftTheSchool_IsNowhere_AndASuspendedStudentStays()
    {
        using Recording r = await RecordingAsync();
        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);
        Assert.Equal((1, 1), (Count(await OverviewAsync(r.Huda), "worthALook"), await StudentsAsync(r.Huda)));
        Assert.Single(await SearchAsync(r.Huda, "1800000001"));

        await WithdrawAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();

        Assert.Equal((0, 0), (Count(await OverviewAsync(r.Huda), "worthALook"), await StudentsAsync(r.Huda)));
        Assert.Empty(await NothingWaitsAsync(r.Huda));
        Assert.Empty(await SearchAsync(r.Huda, "1800000001"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, TryGetAsync(r.Huda, StudentUrl(r.World.Student)));
    }

    // ---- the search

    [Fact]
    public async Task TheSearch_FindsBySomeOfTheNameOrTheNumber_InTheBranchesOfTheCaller_AndNobodyElse()
    {
        using Recording r = await RecordingAsync();
        JsonElement student = (await OpenedAsync(r.Huda, r.World.Student)).GetProperty("student");
        await RegisterAsync(r.World.Ahmed, Riyadh, "1800000003");
        string name = Text(student, "fullNameAr")!;

        foreach (HttpClient client in new[] { r.Huda, r.World.Layla, r.World.Ahmed })
        {
            foreach (string text in new[] { name[..3], $" {Text(student, "studentNumber")} " })
            {
                JsonElement found = Assert.Single(await SearchAsync(client, text));
                Assert.Equal((r.World.Student, Riyadh), (Id(found.GetProperty("student")), found.GetProperty("branchId").GetGuid()));
            }
        }

        // The other student has the same first letters, and was never referred.
        Assert.Empty(await SearchAsync(r.World.Omar, name[..3]));
        Assert.Empty(await SearchAsync(r.Huda, "لا أحد"));
        await AssertInvalidAsync(TryGetAsync(r.Huda, $"{Overview}/search?search=%20"), "search");
    }

    [Fact]
    public async Task TheSearch_GivesTwenty_AndSaysWhenThereAreMore()
    {
        using SectionWorld w = await TuesdayAsync();
        for (int i = 0; i < 19; i++)
        {
            await ReferAsync(w, await RegisterAsync(w.Ahmed, Riyadh, $"18000001{i:00}"));
        }

        JsonElement twenty = await SearchedAsync(w.Huda, "18");
        Assert.Equal((20, false), (Rows(twenty, "items").Length, Is(twenty, "hasMore")));
        await ReferAsync(w, await RegisterAsync(w.Ahmed, Riyadh, "1800000119"));
        JsonElement more = await SearchedAsync(w.Huda, "18");
        Assert.Equal((20, true), (Rows(more, "items").Length, Is(more, "hasMore")));
    }

    // ---- an opened row

    [Fact]
    public async Task AnOpenedRow_HasEveryReason_AndHowTheIepGoes()
    {
        using Recording r = await LongRecordingAsync();
        await MeasureAsync(r, Looks, baseline: 4, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions[..2], Score(Own(r.Iep, Looks), 10), Score(Own(r.Iep, Looks), 10));
        await MasterAsync(r, Says);
        await CreateAsync(r.Huda, r.Iep);

        JsonElement opened = await OpenedAsync(r.Huda, r.World.Student);

        Assert.Equal(["ReportToPublish", "RuleMet"], opened.GetProperty("decisions").EnumerateArray().Select(d => Text(d, "kind")).Order());
        JsonElement iep = opened.GetProperty("iep");
        JsonElement read = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal((Id(r.Iep), "Active"), (Id(iep), Text(iep, "status")));

        // Two of the four objectives are at 100, and nothing was recorded for the others.
        Assert.Equal((50m, 1, 4), (NumberOf(iep.GetProperty("progress"), "percent"), Count(iep.GetProperty("progress"), "mastered"), Count(iep.GetProperty("progress"), "of")));
        Assert.Equal(read.GetProperty("progress").GetRawText(), iep.GetProperty("progress").GetRawText());
        Assert.Equal((2, (await SessionsOfAsync(r.Huda, r.Iep, r.Service)).Length), (Count(iep, "sessionsHeld"), Count(iep, "sessions")));
        Assert.Equal((0, "ToPublish"), (Count(iep, "openFlags"), Text(opened.GetProperty("report"), "status")));
    }

    [Fact]
    public async Task TheReportStatus_FollowsTheNewestReport_AndNotOneThatWasDiscardedOrWithdrawn()
    {
        using Recording r = await RecordingAsync();
        Assert.Equal(("None", null), await StatusAsync());
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 5));

        JsonElement discarded = await CreateAsync(r.Huda, r.Iep);
        Assert.Equal(("ToPublish", null), await StatusAsync());
        await ReadAsync(TryDiscardAsync(r.Huda, discarded, "لا حاجة إليه."));
        Assert.Equal(("None", null), await StatusAsync());

        JsonElement published = await PublishAsync(r.Huda, r.Iep);
        Assert.Equal(("Published", Today), await StatusAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await HoldEachAsync(r.Mohamed, r.Sessions[1..2], Score(Own(r.Iep, Looks), 5));
        Assert.Equal(("DataChanged", Today), await StatusAsync());

        await ReadAsync(TryNewVersionAsync(r.Huda, published), HttpStatusCode.Created);
        Assert.Equal(("ToPublish", null), await StatusAsync());
        await ReadAsync(TryWithdrawAsync(r.Huda, published));
        Assert.Equal(("None", null), await StatusAsync());

        async Task<(string?, string?)> StatusAsync()
        {
            JsonElement report = (await OpenedAsync(r.Huda, r.World.Student)).GetProperty("report");
            return (Text(report, "status"), Text(report, "publishedOn"));
        }
    }

    [Fact]
    public async Task WhoOnlyReads_SeesThatAReportWaits_AndIsNotLedToIt()
    {
        using Recording r = await LongRecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 5));
        JsonElement report = await CreateAsync(r.Huda, r.Iep);
        using HttpClient sara = await SaraAsync();

        JsonElement opened = await OpenedAsync(sara, r.World.Student);

        JsonElement reason = Assert.Single(opened.GetProperty("decisions").EnumerateArray());
        Assert.Equal(("ReportToPublish", true, true), (Text(reason, "kind"), IsNull(reason, "subjectId"), IsNull(reason, "iepId")));
        Assert.Equal("ToPublish", Text(opened.GetProperty("report"), "status"));
        Assert.DoesNotContain(Id(report).ToString(), opened.GetRawText(), StringComparison.OrdinalIgnoreCase);
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotFound, TryGetAsync(sara, ReportUrl(report)));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.attention_list.supervisor_only", TryGetAsync(sara, "/api/v1/iep/attention-list"));
    }

    [Fact]
    public async Task WithoutAnActiveIep_ItIsTheLastOneThatRan_WithHowItEnded_AndWithoutTheSessionsThatTheEndTook()
    {
        using Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 5));
        await CreateAsync(r.Huda, r.Iep);
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[1]));
        Assert.Equal((1, 4), SessionsOf(await OpenedAsync(r.Huda, r.World.Student)));

        await ReadAsync(TryCancelIepAsync(r.Huda, await OnlyIepAsync(r.Huda, r.World.Student)));

        JsonElement opened = await OpenedAsync(r.Huda, r.World.Student);
        JsonElement iep = opened.GetProperty("iep");
        Assert.Equal((Id(r.Iep), "Cancelled", "Cancelled", Today), (Id(iep), Text(iep, "status"), Text(iep, "endedHow"), Text(iep, "endedOn")));
        Assert.Equal((1, 2), SessionsOf(opened));

        // A new IEP has no report yet, and the one that waits is still that of the student.
        Assert.Equal("ToPublish", Text(opened.GetProperty("report"), "status"));
        await ReadAsync(TryMakeDraftAsync(r.Huda, r.World.Student), HttpStatusCode.Created);
        opened = await OpenedAsync(r.Huda, r.World.Student);
        Assert.Equal((Id(r.Iep), "ToPublish"), (Id(opened.GetProperty("iep")), Text(opened.GetProperty("report"), "status")));

        static (int Held, int All) SessionsOf(JsonElement opened) =>
            (Count(opened.GetProperty("iep"), "sessionsHeld"), Count(opened.GetProperty("iep"), "sessions"));
    }

    [Fact]
    public async Task AReportAboutWhoLeft_IsOnNoOverview_AndWaitsForTheirSupervisorsOnAListOfItsOwn()
    {
        using Recording r = await LongRecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions[..1], Score(Own(r.Iep, Looks), 5));
        JsonElement report = await CreateAsync(r.Huda, r.Iep);
        const string ofWhoLeft = $"{Overview}/reports-of-who-left";
        Assert.Empty(await ListAsync(r.Huda, ofWhoLeft));

        await WithdrawAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();

        Assert.Equal(0, Count(await OverviewAsync(r.Huda), "waitingForDecision"));
        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            JsonElement waiting = Assert.Single(await ListAsync(supervisor, ofWhoLeft));
            Assert.Equal((Id(report), r.World.Student), (waiting.GetProperty("reportId").GetGuid(), Id(waiting.GetProperty("student"))));
        }

        foreach (HttpClient other in new[] { r.World.Omar, r.World.Ahmed, r.Mohamed })
        {
            Assert.Empty(await ListAsync(other, ofWhoLeft));
        }

        await ReadAsync(TryDiscardAsync(r.Huda, report, "غادر الطالب."));
        Assert.Empty(await ListAsync(r.Huda, ofWhoLeft));
    }

    // ---- how much it asks the database

    /// <summary>With students in each of the three groups, first two of a kind at most and then more.</summary>
    [Fact]
    public async Task EveryRoute_TakesTheSameQueries_ForAFewStudentsAndForMany_AndTheSecondPageHasTheRest()
    {
        using Recording r = await RecordingAsync();
        SectionWorld w = r.World;
        Guid worthALook = (await CopyForAnotherStudentAsync(w, r.Iep, "1800000003")).Student;
        JsonElement without = Assert.Single(await ListIepsAsync(r.Huda, worthALook));

        // From here on the copies of the first IEP have a session that needs rescheduling.
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await SchoolWorld.MarkAbsentAsync(r.Huda, Riyadh, w.MohamedId, Wednesday);
        await ReferAsync(w, await RegisterAsync(w.Ahmed, Riyadh, "1800000004"));
        await StartAsync(r.Huda, await RegisterAsync(w.Ahmed, Riyadh, "1800000005"));
        await AssertNumbersAsync(2, 1, 1);
        string[] urls =
        [
            OverviewUrl(Riyadh), $"{OverviewUrl(Riyadh)}&kind=Sessions", Branches, $"{Overview}/search?search=18",
            $"{Overview}/nothing-waits?branchId={Riyadh}", StudentUrl(w.Student),
        ];
        int[] forAFew = await CountAsync();

        foreach (int i in new[] { 0, 1, 2 })
        {
            await CopyForAnotherStudentAsync(w, r.Iep, $"180000001{i}");
            await CopyForAnotherStudentAsync(w, without, $"180000002{i}");
            await ReferAsync(w, await RegisterAsync(w.Ahmed, Riyadh, $"180000003{i}"));
            await StartAsync(r.Huda, await RegisterAsync(w.Ahmed, Riyadh, $"180000004{i}"));
        }

        await AssertNumbersAsync(8, 4, 4);
        Assert.Equal(forAFew, await CountAsync());

        Guid[] all = [.. (await NothingWaitsAsync(r.Huda)).Select(Id)];
        JsonElement second = await GetAsync(r.Huda, $"{Overview}/nothing-waits?branchId={Riyadh}&page=2&pageSize=3");
        Assert.Equal(all[3..], Rows(second, "items").Select(Id));
        Assert.Equal((4, 2), (Count(second, "totalCount"), Count(second, "page")));

        async Task AssertNumbersAsync(int waiting, int looks, int nothing)
        {
            JsonElement overview = await OverviewAsync(r.Huda);
            Assert.Equal((waiting, looks, nothing), (Count(overview, "waitingForDecision"), Count(overview, "worthALook"), Count(overview, "nothingWaits")));
        }

        async Task<int[]> CountAsync()
        {
            List<int> counts = [];
            foreach (string url in urls)
            {
                // The least of three: the check of her sign-in and the settings of the branch are cached for a while, and either can expire in between.
                using QueryCounter queries = new();
                List<int> ofThree = [];
                for (int i = 0; i < 3; i++)
                {
                    queries.Reset();
                    await GetAsync(r.Huda, url);
                    ofThree.Add(queries.Count);
                }

                counts.Add(ofThree.Min());
            }

            return [.. counts];
        }
    }

    // ---- reading it

    private static string OverviewUrl(Guid branch) => $"{Overview}?branchId={branch}";

    private static string StudentUrl(Guid student) => $"{Overview}/students/{student}";

    private Task<JsonElement> OverviewAsync(HttpClient client, Guid? branch = null) => GetAsync(client, OverviewUrl(branch ?? Riyadh));

    private static Task<JsonElement> OpenedAsync(HttpClient client, Guid student) => GetAsync(client, StudentUrl(student));

    private Task<JsonElement[]> NothingWaitsAsync(HttpClient client) => ItemsAsync(client, $"{Overview}/nothing-waits?branchId={Riyadh}");

    private static async Task<JsonElement[]> SearchAsync(HttpClient client, string text) => Rows(await SearchedAsync(client, text), "items");

    private static Task<JsonElement> SearchedAsync(HttpClient client, string text) =>
        GetAsync(client, $"{Overview}/search?search={Uri.EscapeDataString(text)}");

    private static Task ReferAsync(SectionWorld w, Guid student) => SendAsync(
        w.Mohamed, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created);

    /// <summary>The special education students of Riyadh.</summary>
    private async Task<int> StudentsAsync(HttpClient client) =>
        Count((await ListAsync(client, Branches)).Single(b => b.GetProperty("branchId").GetGuid() == Riyadh), "students");

    private static JsonElement[] Rows(JsonElement overview, string group) => [.. overview.GetProperty(group).EnumerateArray()];

    private static string[] KindsOf(JsonElement overview) => [.. Rows(overview, "kinds").Select(k => $"{Text(k, "kind")} {Count(k, "students")}")];

    private static int Count(JsonElement of, string property) => of.GetProperty(property).GetInt32();
}
