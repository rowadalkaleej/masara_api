using System.Net;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 100: what waits for a Supervisor in their branches, and for a care team member. Huda is the Supervisor in Riyadh and Omar the one in
/// Jeddah, and Layla is the Head Supervisor. The overdue conversations are in <see cref="Conversations.OverdueTests"/>.</summary>
public sealed class AttentionListTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string List = "/api/v1/iep/attention-list";
    private const string Mine = $"{List}/mine";
    private const string Decision = "waitsForDecision";
    private const string Look = "worthALook";

    /// <summary>None of the last four is better than the first one.</summary>
    private static readonly int[] NoBetter = [6, 5, 6, 4, 6];

    [Fact]
    public async Task ASupervisorHasIt_InTheirBranches_AndTheHeadSupervisorInAnyBranch_AndNobodyElse()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient platform = await Factory.SignInAsAdminAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        // The IEP is in its notice period from the start.
        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            foreach (string url in new[] { List, $"{List}?branchId={Riyadh}" })
            {
                JsonElement item = Assert.Single((await GetAsync(supervisor, url)).GetProperty(Look).EnumerateArray());
                Assert.Equal(("IepEnding", Today, Riyadh), (Text(item, "kind"), Text(item, "since"), item.GetProperty("branchId").GetGuid()));
                Assert.Equal((r.World.Student, Id(r.Iep), Id(r.Iep)),
                    (Id(item.GetProperty("student")), item.GetProperty("subjectId").GetGuid(), item.GetProperty("iepId").GetGuid()));
            }
        }

        Assert.Empty(await WaitingAsync(r.World.Layla, Look, $"{List}?branchId={Jeddah}"));
        Assert.Empty(await WaitingAsync(r.World.Omar, Look));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "common.not_found", TryGetAsync(r.World.Omar, $"{List}?branchId={Riyadh}"));
        foreach (HttpClient other in new[] { sara, coordinator, r.World.Ahmed, platform, r.Mohamed, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.attention_list.supervisor_only", TryGetAsync(other, $"{List}?branchId={Riyadh}"));
            Assert.Empty(await WaitingAsync(other, Decision, Mine));
            Assert.Empty(await WaitingAsync(other, Look, Mine));
        }

        // It goes with the student.
        await MoveBranchAsync(r.World);
        Assert.Empty(await WaitingAsync(r.Huda, Look));
        Assert.Contains($"IepEnding since {Today}", await WaitingAsync(r.World.Omar, Look));
    }

    [Fact]
    public async Task FromTheReferralToTheDraft_EachThingWaitsForADecision_UntilItIsDecided()
    {
        using SectionWorld w = await TuesdayAsync();
        Guid other = await RegisterAsync(w.Ahmed, Riyadh, "1800000002");
        Guid referral = Id(await SendAsync(
            w.Mohamed, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = other, report = "لا يتابع الدرس." }, HttpStatusCode.Created));
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ReadAsync(guardian.UploadAsync($"{Diagnosis}/my-children/{w.Student}/report-uploads", Pdf, "report.pdf"), HttpStatusCode.Created);
        Submitted s = await SubmitAsync(w);
        Assert.Equal(
            [$"DiagnosisToApprove since {Today}", $"GuardianUpload since {Today}", $"Referral since {Today}"], Sorted(await WaitingAsync(w.Huda, Decision)));

        await SendAsync(w.Huda, HttpMethod.Post, $"{Diagnosis}/referrals/{referral}/decline", new { reason = "لا حاجة." }, HttpStatusCode.OK);
        await ReadAsync(TryApproveAsync(w.Huda, w.Diagnosis, Approval(
            w.World.Catalog.Developmental, [Propose(s.Name, "AddToIep", 1), Propose(s.Eye, "AddToIep", 2), Propose(s.Words, "AddToIep", 3)])));
        await DrainOutboxAsync();
        Assert.Equal([$"DraftIep since {Today}", $"GuardianUpload since {Today}"], Sorted(await WaitingAsync(w.Huda, Decision)));

        // What a care team member writes or suggests.
        JsonElement iep = await PendingOfAsync(w, w.Mohamed, await OnlyIepAsync(w.Huda, w.Student), "Waves");
        Guid social = await ServiceAsync(w, "SOCIAL");
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        JsonElement suggestion = await ItemAsync(w.Huda, Decision, "Suggestion");
        Assert.Equal(Id(Own(iep, "Waves")), (await ItemAsync(w.Huda, Decision, "PendingObjective")).GetProperty("subjectId").GetGuid());
        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(iep, "Waves")));
        await ReadAsync(TryPostAsync(w.Huda, iep, $"suggestions/{suggestion.GetProperty("subjectId").GetGuid()}/reject", new { reason = "ليس الآن." }));
        Assert.Equal([$"DraftIep since {Today}", $"GuardianUpload since {Today}"], Sorted(await WaitingAsync(w.Huda, Decision)));

        await ReadAsync(TryCancelIepAsync(w.Huda, iep));
        Assert.Equal([$"GuardianUpload since {Today}"], await WaitingAsync(w.Huda, Decision));
    }

    [Fact]
    public async Task RuleMet_AReport_AProposedChange_AndASessionLeftOpen_AreThere_UntilSomebodyDealsWithThem()
    {
        using Recording r = await LongRecordingAsync();
        await MeasureAsync(r, Looks, rule: (1, true));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 10));
        JsonElement session = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, session, Record(Percent(Own(r.Iep, Answers), 1, 5))));
        JsonElement report = await CreateAsync(r.Huda, r.Iep);

        Assert.Equal(
            [$"ReportToPublish since {Today}", $"RuleMet since {Today}", $"SessionChange since {Today}"], Sorted(await WaitingAsync(r.Huda, Decision)));
        Assert.Equal(Id(Own(r.Iep, Looks)), (await ItemAsync(r.Huda, Decision, "RuleMet")).GetProperty("subjectId").GetGuid());
        Assert.Equal(Id(session), (await ItemAsync(r.Huda, Decision, "SessionChange")).GetProperty("subjectId").GetGuid());

        // Mohamed is responsible for the objective, and does not decide.
        Assert.Empty(await WaitingAsync(r.Mohamed, Decision, Mine));
        Assert.Empty(await WaitingAsync(r.Mohamed, Look, Mine));

        await ReadAsync(TryRejectAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        await ReadAsync(TryDiscardAsync(r.Huda, report, "لا حاجة إليه."));
        Assert.Equal([$"RuleMet since {Today}"], await WaitingAsync(r.Huda, Decision));

        // Another rule takes it back to In progress, and with the first one it waits again until it is confirmed.
        await MeasureAsync(r, Looks, rule: (2, true));
        Assert.Empty(await WaitingAsync(r.Huda, Decision));
        await MeasureAsync(r, Looks, rule: (1, true));
        Assert.Equal([$"RuleMet since {Today}"], await WaitingAsync(r.Huda, Decision));
        await MasterAsync(r, Looks);
        Assert.Empty(await WaitingAsync(r.Huda, Decision));

        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        Assert.Empty(await WaitingAsync(r.Huda, Look));
        Factory.Clock.Advance(TimeSpan.FromMinutes(90));
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal([$"SessionLeftOpen since {Today}"], await WaitingAsync(huda, Look));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], Record(Percent(Own(r.Iep, Answers), 1, 5))));
        Assert.Empty(await WaitingAsync(huda, Look));
    }

    [Fact]
    public async Task WhenAMemberLeft_TheirObjectivesAndSessionsWaitToBeReassigned_SinceThatDay()
    {
        using Recording r = await LongRecordingAsync();
        await RemoveMemberAsync(r.World.Layla, r.World.Student, r.World.MohamedId);
        await RunJobAsync("iep.reassignments");
        MoveToDate(Thursday, 10);
        await RunJobAsync("iep.reassignments");
        using HttpClient huda = await LaterAsync("huda");

        Assert.Equal([$"ToReassign since {Today}"], await WaitingAsync(huda, Decision));

        await AddMemberAsync(huda, r.World.Student, r.World.MohamedId);
        Assert.Empty(await WaitingAsync(huda, Decision));

        // The next time counts anew.
        await RunJobAsync("iep.reassignments");
        await RemoveMemberAsync(huda, r.World.Student, r.World.MohamedId);
        Assert.Equal([$"ToReassign since {Thursday}"], await WaitingAsync(huda, Decision));
    }

    [Fact]
    public async Task ASessionThatNeedsRescheduling_WaitsForTheSupervisorsAlone_UntilItsReasonIsOverOrItIsMoved()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Thursday));
        Assert.Empty(await WaitingAsync(r.Huda, Decision));

        await SchoolWorld.AddDayOffAsync(r.Huda, Riyadh, "إجازة", Wednesday);
        Guid second = await SchoolWorld.AddDayOffAsync(r.Huda, Riyadh, "إجازة أخرى", Thursday);

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            JsonElement[] items = [.. (await GetAsync(supervisor, List)).GetProperty(Decision).EnumerateArray()];
            Assert.All(items, i => Assert.Equal(("NeedsRescheduling", Today, r.World.Student, Id(r.Iep)),
                (Text(i, "kind"), Text(i, "since"), Id(i.GetProperty("student")), i.GetProperty("iepId").GetGuid())));
            Assert.Equal(new[] { Id(r.Sessions[0]), Id(r.Sessions[1]) }.Order(), items.Select(i => i.GetProperty("subjectId").GetGuid()).Order());
        }

        // Mohamed holds both, and does not decide.
        Assert.Empty(await WaitingAsync(r.Mohamed, Decision, Mine));
        Assert.Empty(await WaitingAsync(r.Mohamed, Look, Mine));
        Assert.Empty(await WaitingAsync(r.World.Omar, Decision));

        await SendAsync(r.Huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{second}", null, HttpStatusCode.NoContent);
        Assert.Equal(Id(r.Sessions[0]), (await ItemAsync(r.Huda, Decision, "NeedsRescheduling")).GetProperty("subjectId").GetGuid());
        await ReadAsync(TryPlanAsync(r.Huda, r.Sessions[0], Thursday));
        Assert.Empty(await WaitingAsync(r.Huda, Decision));
    }

    [Fact]
    public async Task ASessionWithTwoReasons_IsOneItem_SinceTheFirstThatStillHolds_UntilItsDayHasPassed()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        Guid absence = await SchoolWorld.MarkAbsentAsync(r.Huda, Riyadh, r.World.MohamedId, Wednesday);
        MoveToDate(Wednesday, 7);
        using HttpClient huda = await LaterAsync("huda");
        await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة", Wednesday);
        Assert.Equal([$"NeedsRescheduling since {Today}"], await WaitingAsync(huda, Decision));

        await SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{absence}", null, HttpStatusCode.NoContent);
        Assert.Equal([$"NeedsRescheduling since {Wednesday}"], await WaitingAsync(huda, Decision));

        MoveToDate(Thursday, 7);
        using HttpClient thursday = await LaterAsync("huda");
        Assert.Empty(await WaitingAsync(thursday, Decision));
    }

    /// <summary>The message that the member left is not delivered yet, so nothing says since when their session waits.</summary>
    [Fact]
    public async Task WhenNothingSaysSinceWhenASessionNeedsRescheduling_ItWaitsSinceToday()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Thursday));
        await RemoveMemberAsync(r.World.Layla, r.World.Student, r.World.MohamedId);
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");

        Assert.Equal([$"NeedsRescheduling since {Wednesday}", $"ToReassign since {Wednesday}"], Sorted(await WaitingAsync(huda, Decision)));
    }

    /// <summary>The IEP of a student who left stays Active until somebody ends it.</summary>
    [Fact]
    public async Task ASessionThatNeedsRescheduling_StaysWhileTheStudentIsSuspended_AndGoesWhenTheyLeave()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await CopyForAnotherStudentAsync(r.World, r.Iep, "1800000003");
        await SchoolWorld.AddDayOffAsync(r.Huda, Riyadh, "إجازة", Wednesday);
        string one = $"NeedsRescheduling since {Today}";

        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);
        Assert.Equal([one, one], await WaitingAsync(r.Huda, Decision));

        await WithdrawAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();
        Assert.NotEqual(r.World.Student, Id((await ItemAsync(r.Huda, Decision, "NeedsRescheduling")).GetProperty("student")));
    }

    [Fact]
    public async Task TheFlagsAndTheDueChecks_AreWorthALook_AndAMemberHasThoseOfTheirOwnObjectives()
    {
        using Recording r = await LongRecordingAsync();
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "settings", SettingsWith(r.Iep, s => s["followUpCheckDays"] = 1)));
        await MasterAsync(r, Says);
        await HoldEachAsync(r.Mohamed, await SessionsAsync(r, 8), [.. NoBetter.Select(s => Score(Own(r.Iep, Looks), s))]);
        Assert.Equal([$"NoImprovement since {Today}"], await WaitingAsync(r.Huda, Look));

        const string later = "2030-02-05";
        MoveToDate(later, 10);
        await RunJobAsync("iep.review-flags");
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient rami = await LaterAsync("rami");

        // The one that waits longest comes first.
        string[] his = [$"NoImprovement since {Today}", $"CheckDue since {Wednesday}", $"NoSession since {later}", $"NoSession since {later}"];
        Assert.Equal(his, await WaitingAsync(mohamed, Look, Mine));

        // Each says which objective it is about, and nothing of its results.
        JsonElement[] items = [.. (await GetAsync(mohamed, Mine)).GetProperty(Look).EnumerateArray()];
        Assert.Equal([Looks, Says], items[..2].Select(i => Text(i.GetProperty("objective"), "en")));
        Assert.All(items, i => Assert.Equal(
            ["branchId", "iepId", "kind", "objective", "since", "student", "subjectId"], i.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)));
        Assert.Equal([$"NoSession since {later}"], await WaitingAsync(rami, Look, Mine));
        string[] all = [.. his, $"NoSession since {later}"];
        Assert.Equal(all, await WaitingAsync(huda, Look));
        Assert.Empty(await WaitingAsync(huda, Decision));

        // An answer leaves the flag, and nobody has to do anything about it any more. The check goes with its result.
        JsonElement flag = Own(await OnlyIepAsync(mohamed, r.World.Student), Looks).GetProperty("reviewFlags").EnumerateArray().Single(f => Text(f, "kind") == "NoImprovement");
        string url = $"objectives/{Id(Own(r.Iep, Looks))}/review-flags/{Id(flag)}";
        await ReadAsync(TryPostAsync(mohamed, r.Iep, $"{url}/answer", new { note = "نجرّب بطاقات الصور." }));
        Assert.Equal(his[1..], await WaitingAsync(mohamed, Look, Mine));
        Assert.Equal(all[1..], await WaitingAsync(huda, Look));
        await ReadAsync(TryStartAsync(mohamed, (await SessionsOfAsync(huda, r.Iep, r.Service))[5]));
        await ReadAsync(TrySignSessionAsync(
            mohamed, (await SessionsOfAsync(huda, r.Iep, r.Service))[5], RecordOf(later, 45, null, null, Count(Own(r.Iep, Says), 13))));
        Assert.Equal([$"NoSession since {later}", $"NoSession since {later}"], await WaitingAsync(mohamed, Look, Mine));
    }

    [Fact]
    public async Task AReviewDate_AndADueReDiagnosis_AreWorthALook_UntilAReDiagnosisIsStarted()
    {
        using SectionWorld w = await TuesdayAsync();
        await ApproveEmptyAsync(w, w.Diagnosis, w.World.Catalog.Developmental, "UnderObservation", reviewDate: InDays(1));
        await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Put, $"{Diagnosis}/students/{w.Student}/re-diagnosis-due-date", new { dueOn = InDays(2) }, null));
        Assert.Empty(await WaitingAsync(w.Huda, Look));

        MoveToDate(Wednesday, 10);
        await RunJobAsync("diagnosis.review-reminders");
        MoveToDate(Thursday, 10);
        await RunJobAsync("diagnosis.re-diagnosis-reminders");
        using HttpClient huda = await LaterAsync("huda");
        Assert.Equal([$"ReviewDate since {Wednesday}", $"ReDiagnosisDue since {Thursday}"], await WaitingAsync(huda, Look));

        await SendAsync(huda, HttpMethod.Post, $"{Diagnosis}/students/{w.Student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() }, HttpStatusCode.Created);
        Assert.Empty(await WaitingAsync(huda, Look));
    }

    [Fact]
    public async Task WhenTheStudentLeaves_NothingOfThemWaitsForAnybody()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryNumbersAsync(1));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 5), Score(Own(r.Iep, Looks), 5));
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ReadAsync(guardian.UploadAsync($"{Diagnosis}/my-children/{r.World.Student}/report-uploads", Pdf, "report.pdf"), HttpStatusCode.Created);
        Assert.Equal([$"NoImprovement since {Today}"], await WaitingAsync(r.Mohamed, Look, Mine));
        Assert.Equal([$"GuardianUpload since {Today}"], await WaitingAsync(r.Huda, Decision));

        await WithdrawAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();

        Assert.Empty(await WaitingAsync(r.Mohamed, Look, Mine));
        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            Assert.Empty(await WaitingAsync(supervisor, Decision));
            Assert.Empty(await WaitingAsync(supervisor, Look));
        }

        Task<HttpResponseMessage> TryNumbersAsync(int sessions) =>
            TryPutAsync(r.Huda, r.Iep, "settings", SettingsWith(r.Iep, s => s["sessionsWithoutImprovement"] = sessions));
    }

    /// <summary>It goes by the staff role alone, as everything about an IEP.</summary>
    [Fact]
    public async Task WhileTheStudentIsSuspended_WhatWaitsStaysThere()
    {
        using Recording r = await RecordingAsync();
        string[] before = await WaitingAsync(r.Huda, Look);
        Assert.NotEmpty(before);

        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);

        Assert.Equal(before, await WaitingAsync(r.Huda, Look));
    }

    [Fact]
    public async Task TheHeadSupervisor_HasItInEveryBranch_WhateverPermissionsTheRoleHas()
    {
        using Recording r = await RecordingAsync();
        string role = $"/api/v1/identity/roles/{await Factory.RoleIdAsync(HeadSupervisor)}";
        string[] all = [.. (await GetAsync(r.World.Ahmed, role)).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];
        const string students = "students.students.view";
        Assert.Contains(students, all);

        await SendAsync(r.World.Ahmed, HttpMethod.Put, $"{role}/permissions", new { permissions = all.Where(p => p != students) }, HttpStatusCode.OK);
        try
        {
            Assert.Equal([$"IepEnding since {Today}"], await WaitingAsync(r.World.Layla, Look));
            Assert.Equal([$"IepEnding since {Today}"], await WaitingAsync(r.World.Layla, Look, $"{List}?branchId={Riyadh}"));
        }
        finally
        {
            await SendAsync(r.World.Ahmed, HttpMethod.Put, $"{role}/permissions", new { permissions = all }, HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task TheList_TakesTheSameQueries_ForTwoStudentsAndForMany()
    {
        using Recording r = await RecordingAsync();
        await CopyForAnotherStudentAsync(r.World, r.Iep, "1800000003");

        // Once before it counts: the check of her sign-in is cached for a few seconds only.
        await WaitingAsync(r.Huda, Look);
        using QueryCounter queries = new();
        Assert.Equal(2, (await WaitingAsync(r.Huda, Look)).Length);
        int forTwo = queries.Count;
        foreach (string idNumber in new[] { "1800000004", "1800000005", "1800000006", "1800000007" })
        {
            await CopyForAnotherStudentAsync(r.World, r.Iep, idNumber);
        }

        await WaitingAsync(r.Huda, Look);
        queries.Reset();
        Assert.Equal(6, (await WaitingAsync(r.Huda, Look)).Length);

        Assert.Equal(forTwo, queries.Count);
    }

    [Fact]
    public async Task TheSessionsThatNeedRescheduling_TakeTheSameQueries_ForTwoStudentsAndForMany()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await CopyForAnotherStudentAsync(r.World, r.Iep, "1800000003");
        await SchoolWorld.MarkAbsentAsync(r.Huda, Riyadh, r.World.MohamedId, Wednesday);

        await WaitingAsync(r.Huda, Decision);
        using QueryCounter queries = new();
        Assert.Equal(2, (await WaitingAsync(r.Huda, Decision)).Length);
        int forTwo = queries.Count;
        foreach (string idNumber in new[] { "1800000004", "1800000005", "1800000006", "1800000007" })
        {
            await CopyForAnotherStudentAsync(r.World, r.Iep, idNumber);
        }

        await WaitingAsync(r.Huda, Decision);
        queries.Reset();
        Assert.Equal(6, (await WaitingAsync(r.Huda, Decision)).Length);

        Assert.Equal(forTwo, queries.Count);
    }

    /// <summary>Both found it before either had the lock.</summary>
    [Fact]
    public async Task TwoHostsAtOnce_KeepOnceSinceWhenThereIsSomethingToReassign()
    {
        using Recording r = await LongRecordingAsync();
        await RemoveMemberAsync(r.World.Layla, r.World.Student, r.World.MohamedId);

        await InTurnAsync(r.World, JobAsync, JobAsync);

        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.reassignment_notices"));
        Assert.Equal([$"ToReassign since {Today}"], await WaitingAsync(r.Huda, Decision));

        // So it is when there is nothing left.
        await AddMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        await InTurnAsync(r.World, JobAsync, JobAsync);
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.reassignment_notices"));

        async Task<HttpResponseMessage> JobAsync()
        {
            await using AsyncServiceScope host = Factory.Services.CreateAsyncScope();
            await host.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "iep.reassignments").RunAsync(CancellationToken.None);
            return new HttpResponseMessage();
        }
    }

    // ---- reading it

    /// <summary>"RuleMet since 2030-01-15" for each item of the group, in the order of the answer.</summary>
    private static async Task<string[]> WaitingAsync(HttpClient client, string group, string url = List) =>
        [.. (await GetAsync(client, url)).GetProperty(group).EnumerateArray().Select(i => $"{Text(i, "kind")} since {Text(i, "since")}")];

    private static async Task<JsonElement> ItemAsync(HttpClient client, string group, string kind) =>
        (await GetAsync(client, List)).GetProperty(group).EnumerateArray().Single(i => Text(i, "kind") == kind);

    private static string[] Sorted(string[] items) => [.. items.Order(StringComparer.Ordinal)];
}
