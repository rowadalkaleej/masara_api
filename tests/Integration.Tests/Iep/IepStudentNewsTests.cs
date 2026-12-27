using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 86: the student of an open IEP moves to another branch, leaves the school, or is no longer Eligible. Nothing on
/// the IEP changes by it. Omar is the Supervisor in Jeddah.</summary>
public sealed class IepStudentNewsTests(ApiFactory factory) : ClassTestBase(factory)
{
    private const string ProvidersKey = "iep.providers_to_set";
    private const string LeftKey = "iep.student_left";
    private const string CanReDiagnose = "canStartReDiagnosis";
    private const string CanPrepareNext = "canPrepareNext";
    private const string EligibilityKey = "iep.eligibility_changed";
    private const string SentKey = "iep.pending_objective_sent";
    private const string RejectedKey = "iep.pending_objective_rejected";
    private const string SuggestionKey = "iep.suggestion_waiting";
    private const string NearKey = "iep.activation_near";
    private const string NoticeKey = "iep.notice_started";

    private static readonly string[] WhatStays =
    [
        "status", "startDate", "endDate", "activateBy", "academicServices", "skillServices", "services", "presentLevel", "accommodations", "placement",
        "sessionForms", "sections", "guardianView", "version",
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AfterAMove_TheIepIsTheSame_AndGoesByTheNewBranch(bool active)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        iep = active ? await ActivateAsync(w, iep) : await ReadyAsync(w, iep);
        await ReadAsync(TryPutAsync(w.Layla, iep, "family-priorities", new { text = "النوم" }));
        JsonElement before = await OnlyIepAsync(w.Layla, w.Student);
        JsonElement[] history = await HistoryAsync(w.Layla, iep);

        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();

        JsonElement after = await OnlyIepAsync(w.Layla, w.Student);
        Assert.Equal(active ? "Active" : "Draft", Text(after, "status"));
        Assert.All(WhatStays, p => Assert.Equal(before.GetProperty(p).GetRawText(), after.GetProperty(p).GetRawText()));
        Assert.Equal(history.Select(h => h.GetRawText()), (await HistoryAsync(w.Layla, iep)).Select(h => h.GetRawText()));

        // The Supervisor of the old branch, and the care team member who works there.
        foreach (HttpClient ofRiyadh in new[] { w.Huda, w.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, ofRiyadh.GetAsync(TestApi.Url(IepUrl(Id(iep)))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, ofRiyadh.GetAsync(TestApi.Url(IepsOf(w.Student))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryPutAsync(ofRiyadh, iep, "family-priorities", new { text = "الأكل" }));
        }

        Assert.True(Is(await GetAsync(w.Omar, IepUrl(Id(iep))), "canEdit"));
        await ReadAsync(TryPutAsync(w.Omar, iep, "family-priorities", new { text = "الأكل" }));
        await ReadAsync(TryPutAsync(w.Layla, iep, "student-views", new { text = "الرسم" }));
        Assert.Equal(["layla", "omar"], (await HistoryAsync(w.Omar, iep)).Take(2).Select(h => NameOf(h.GetProperty("by"))));

        // The staff to choose from are those of the new branch.
        JsonElement[] staff = await ItemsAsync(w.Omar, $"{IepUrl(Id(iep))}/services/staff?pageSize=100");
        Assert.Contains(staff, s => Text(s, "fullName") == "omar");
        Assert.DoesNotContain(staff, s => Text(s, "fullName") == "huda");
    }

    [Fact]
    public async Task TheNewSupervisorsAreAskedOnceForProviders_UntilEveryRunningServiceHasOneWithAccess()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient lina = await StaffAsync(w.Ahmed, "lina", Specialist, Jeddah);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await AddSessionAsync(w.Huda, iep, Session(await ServiceAsync(w, "SECOND"), w.MohamedId));
        iep = await ActivateAsync(w, iep);
        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(w.Omar, ProvidersKey));
        Assert.Equal(IepLink(iep), Text(told, "link"));
        Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
        foreach (HttpClient other in new[] { w.Huda, w.Layla, w.Mohamed, lina })
        {
            Assert.Empty(await ToldAsync(other, ProvidersKey));
        }

        // An edit of something else, a new member of the care team and the first of the two are not enough.
        Guid linaId = await Factory.UserIdAsync("lina@masara.test");
        await ReadAsync(TryPutAsync(w.Omar, iep, "family-priorities", new { text = "النوم" }));
        await AddMemberAsync(w.Omar, w.Student, linaId);
        JsonElement[] services = SessionServices(await GetAsync(w.Omar, IepUrl(Id(iep))));
        await ReadAsync(TryPutAsync(w.Omar, iep, UrlOf(services[0], "/provider"), new { providerId = linaId }));
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Omar, ProvidersKey, waiting: 1, handled: 0);

        // The other one ends today.
        await ReadAsync(TryPostAsync(w.Omar, iep, UrlOf(services[1], "/end"), new { endDate = InDays(0) }));
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Omar, ProvidersKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task WhenTheProvidersWereSetBeforeTheMessageGoesOut_NobodyIsAsked()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient lina = await StaffAsync(w.Ahmed, "lina", Specialist, Jeddah);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();
        await MoveToJeddahAsync(w.Ahmed, w.Student);

        Guid linaId = await Factory.UserIdAsync("lina@masara.test");
        await AddMemberAsync(w.Omar, w.Student, linaId);
        string service = UrlOf(Assert.Single(SessionServices(await GetAsync(w.Omar, IepUrl(Id(iep))))), "/provider");
        await ReadAsync(TryPutAsync(w.Omar, iep, service, new { providerId = linaId }));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(w.Omar, ProvidersKey));
        Assert.Equal(iep.GetProperty("id").GetGuid(), Id(await OnlyIepAsync(lina, w.Student)));
    }

    [Fact]
    public async Task ADraft_IsTheNewSupervisorsToFinish_AndTheReminderGoesToThem()
    {
        MoveTo(1, 10);
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await DraftAsync(w);
        await AssertWaitingAsync(reem, DraftCreatedKey, waiting: 1, handled: 0);

        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();

        await AssertWaitingAsync(reem, DraftCreatedKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(w.Omar, DraftCreatedKey, waiting: 1, handled: 0);
        Assert.Equal(IepLink(iep), Text(Assert.Single(await ToldAsync(w.Omar, DraftCreatedKey)), "link"));
        Assert.Empty(await ToldAsync(w.Omar, ProvidersKey));

        MoveTo(12, 10);
        await RunJobAsync("iep.activation-reminders");
        Assert.Single(await ToldLaterAsync("omar", Jeddah, NearKey));
        Assert.Empty(await ToldLaterAsync("huda", Riyadh, NearKey));
    }

    [Fact]
    public async Task WhatWaitedInTheOldBranch_IsHandledWithTheMove_ButNotForWhoSupervisesBoth()
    {
        using SectionWorld w = await SectionWorldAsync();
        await CreateUserAsync(w.Ahmed, "reem", Supervisor, Riyadh, Jeddah);
        using HttpClient reem = await SignInNewUserAsync("reem", Riyadh);
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"], Words(new { en = "First" })));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"], Words(new { en = "Second" })));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", ForAll(time)));
        await ReadAsync(TryRejectObjectiveAsync(w.Layla, iep, Own(iep, "Second")));
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, SuggestionKey, waiting: 1, handled: 0);
        await AssertWaitingAsync(w.Mohamed, RejectedKey, waiting: 1, handled: 0);

        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();

        Assert.All(await ToldAsync(w.Huda, SentKey), n => Assert.False(IsNull(n, "handledAt")));
        await AssertWaitingAsync(w.Huda, SuggestionKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(w.Mohamed, RejectedKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(reem, SuggestionKey, waiting: 1, handled: 0);
        Assert.Single(await ToldAsync(reem, SentKey), n => IsNull(n, "handledAt"));
        await AssertWaitingAsync(reem, ProvidersKey, waiting: 1, handled: 0);
    }

    [Fact]
    public async Task ThatTheIepIsNearItsEnd_IsHandledWithTheMove_ForWhoLosesTheAccess()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, await DraftAsync(w)), InDays(10)));
        await RunJobAsync("iep.end-notices");
        await DrainOutboxAsync();
        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 1, handled: 0);

        await MoveToJeddahAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();

        await AssertWaitingAsync(w.Huda, NoticeKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(w.Mohamed, NoticeKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(w.Omar, ProvidersKey, waiting: 1, handled: 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatTheSupervisorsWereToldOfTheStudent_IsHandled_OnceTheyEndTheIep(bool byCancelling)
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental, "NotEligible");
        await WithdrawAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, LeftKey, waiting: 1, handled: 0);
        await AssertWaitingAsync(reem, EligibilityKey, waiting: 1, handled: 0);

        await ReadAsync(byCancelling ? TryCancelIepAsync(w.Huda, iep) : TryCompleteAsync(w.Huda, iep));
        await DrainOutboxAsync();

        await AssertWaitingAsync(reem, LeftKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(reem, EligibilityKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AMoveToAnotherGroup_AndAMoveWithoutAnOpenIep_TellNoSupervisor()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await MoveToGroupAsync(w, c, c.School.GroupB);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(w.Huda, ProvidersKey));

        await SetStatusAsync(Id(iep), "Completed");
        await TransferToJeddahAsync(w, c);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(w.Omar, ProvidersKey));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WhenTheStudentLeaves_TheSupervisorsAreTold_AndTheIepStaysAsItIs(bool active, bool byTheEnrolment)
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using ClassWorld c = await ClassWorldAsync(w);
        JsonElement iep = await DraftAsync(w);
        iep = active ? await ActivateAsync(w, iep) : iep;
        await DrainOutboxAsync();
        JsonElement before = await OnlyIepAsync(w.Huda, w.Student);
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        if (byTheEnrolment)
        {
            await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/enrolments/{c.Enrolment}/withdraw", new { }, HttpStatusCode.OK);
        }
        else
        {
            await WithdrawAsync(w.Ahmed, w.Student);
        }

        await DrainOutboxAsync();

        foreach (HttpClient supervisor in new[] { w.Huda, reem })
        {
            await AssertWaitingAsync(supervisor, LeftKey, waiting: 1, handled: 0);
            Assert.Equal(IepLink(iep), Text(Assert.Single(await ToldAsync(supervisor, LeftKey)), "link"));
        }

        Assert.Empty(await ToldAsync(w.Omar, LeftKey));

        // Only a re-diagnosis cannot be started any more, nor the next IEP prepared, which is about the student.
        JsonElement after = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal((true, false), (Is(before, CanReDiagnose), Is(after, CanReDiagnose)));
        Assert.Equal((active, false), (Is(before, CanPrepareNext), Is(after, CanPrepareNext)));
        Assert.Equal(PartsOf(before), PartsOf(after));
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);

        // An edit decides nothing. Being back does.
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, LeftKey, waiting: 1, handled: 0);
        await SendAsync(w.Ahmed, HttpMethod.Put, $"{Students}/{w.Student}/status", new { status = "Active" }, HttpStatusCode.OK);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, LeftKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AStudentWhoIsEnrolledAgain_IsBack_SoTheMessageIsHandled()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        using ClassWorld c = await ClassWorldAsync(w);
        await ActivateAsync(w, await DraftAsync(w));
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/enrolments/{c.Enrolment}/withdraw", new { }, HttpStatusCode.OK);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, LeftKey, waiting: 1, handled: 0);

        // The enrolment that ended still has the current term.
        await EnrolAsync(w, c.School, c.School.T3);
        await DrainOutboxAsync();

        await AssertWaitingAsync(reem, LeftKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(w.Huda, LeftKey, waiting: 0, handled: 1);
    }

    [Fact]
    public async Task AFirstEnrolment_TellsTheStaffNothing()
    {
        using SectionWorld w = await SectionWorldAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(w.Ahmed, Riyadh, Jeddah);
        await ActivateAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();
        string[] before = await ToldOfAllAsync();

        await EnrolAsync(w, school, school.T2);
        await DrainOutboxAsync();

        Assert.Equal(before, await ToldOfAllAsync());

        async Task<string[]> ToldOfAllAsync()
        {
            List<string> told = [];
            foreach (HttpClient client in new[] { w.Huda, w.Omar, w.Layla, w.Mohamed })
            {
                told.Add((await GetAsync(client, "/api/v1/notifications/me?pageSize=100")).GetRawText());
            }

            return [.. told];
        }
    }

    [Fact]
    public async Task NobodyIsTold_OfAStudentWhoLeft_WithoutAnOpenIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        await SetStatusAsync(Id(await DraftAsync(w)), "Cancelled");
        await WithdrawAsync(w.Ahmed, w.Student);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(w.Huda, LeftKey));
    }

    [Theory]
    [InlineData("NotEligible", "Not eligible", "غير مؤهل")]
    [InlineData("UnderObservation", "Under observation", "تحت الملاحظة")]
    public async Task AReDiagnosisThatIsNotEligible_IsToldWhileAnIepIsActive_AndAnEligibleOneSettlesIt(string outcome, string en, string ar)
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental, outcome);
        await DrainOutboxAsync();

        // Who approved it is told too: it decides nothing about the IEP.
        foreach (HttpClient supervisor in new[] { w.Huda, reem })
        {
            JsonElement told = Assert.Single(await ToldAsync(supervisor, EligibilityKey));
            Assert.Equal(IepLink(iep), Text(told, "link"));
            Assert.Contains(en, Text(told, "bodyEn"), StringComparison.Ordinal);
            Assert.Contains(ar, Text(told, "bodyAr"), StringComparison.Ordinal);
        }

        Assert.Empty(await ToldAsync(w.Omar, EligibilityKey));
        JsonElement after = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(("Active", Version(iep)), (Text(after, "status"), Version(after)));
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);

        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);
        await DrainOutboxAsync();
        await AssertWaitingAsync(reem, EligibilityKey, waiting: 0, handled: 1);
        Assert.Equal(["Draft", "Active"], (await ListIepsAsync(w.Huda, w.Student)).Select(i => Text(i, "status")));
    }

    [Fact]
    public async Task ReDiagnosedAsNotEligible_NobodyIsTold_WhileTheIepIsADraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental, "NotEligible");
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(w.Huda, EligibilityKey));
        Assert.Equal(iep.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
    }

    private static Task EnrolAsync(SectionWorld w, SchoolWorld school, Guid startTerm) =>
        SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA, startTermId = startTerm }, HttpStatusCode.Created);

    private static (string, string)[] PartsOf(JsonElement iep) =>
        [.. iep.EnumerateObject().Where(p => p.Name is not (CanReDiagnose or CanPrepareNext)).Select(p => (p.Name, p.Value.GetRawText()))];
}
