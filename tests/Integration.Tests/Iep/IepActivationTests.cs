using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 82: activating a Draft IEP. What stands in the way, who may, never two Active, and that the IEP is edited as
/// before afterwards.</summary>
public sealed class IepActivationTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string Incomplete = "iep.activation.incomplete";
    private const string DraftOnly = "iep.activation.draft_only";
    private const string StudentLeft = "iep.activation.student_left";

    private static readonly string[] Everything = ["Placement", "ApprovedObjective", "SessionService", "BehaviourPlan", "FamilyRole"];

    [Fact]
    public async Task EverythingThatIsMissing_IsNamed_BeforeAndInTheRefusal_UntilNothingIs()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid model = await StrategyAsync(w, "MODEL");
        JsonElement iep = await DraftAsync(w);

        // On the standard template no section is in the way.
        await AssertMissingAsync(w, iep, "Placement", "ApprovedObjective", "SessionService");
        await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => (s["behaviourPlan"], s["familyRole"], s["transitionPlan"]) = ("Required", "Required", "Shown"))));
        await AssertMissingAsync(w, iep, Everything);

        // A Pending objective does not count.
        JsonElement read = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry EYE"]));
        await AssertMissingAsync(w, iep, Everything);
        await ReadAsync(TryApproveObjectiveAsync(w.Huda, iep, Own(read)));
        await AssertMissingAsync(w, iep, "Placement", "SessionService", "BehaviourPlan", "FamilyRole");

        await ReadyAsync(w, iep);
        await AssertMissingAsync(w, iep, "BehaviourPlan", "FamilyRole");

        // How the school contacts the family is no entry.
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-role", new { contactHow = "اتصال" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", new
        {
            behaviour = "يصرخ", likelyReason = "Attention", strategyIds = new[] { model }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده", whatToDo = "نمدح",
        }));
        await AssertMissingAsync(w, iep, "FamilyRole");
        await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices", Practice(Id(Own(read)), "Tell stories")));

        Assert.Empty(Strings(await ActivationAsync(w.Huda, iep), "missing"));
        Assert.Equal("Active", Text(await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100))), "status"));
    }

    [Fact]
    public async Task AResponsiblePersonOrProviderWithoutAccess_AndAnEndedService_DoNotCount()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        string service = UrlOf(Assert.Single(SessionServices(iep)));

        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await AssertMissingAsync(w, iep, "ApprovedObjective", "SessionService");

        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        await ReadAsync(TryGiveToAsync(w.Huda, iep, Own(iep, "Counts to ten"), ramiId));
        await AssertMissingAsync(w, iep, "SessionService");
        await ReadAsync(TryPutAsync(w.Huda, iep, $"{service}/provider", new { providerId = ramiId }));
        Assert.Empty(Strings(await ActivationAsync(w.Huda, iep), "missing"));

        await ReadAsync(TryPostAsync(w.Huda, iep, $"{service}/end", new { endDate = InDays(0) }));
        await AssertMissingAsync(w, iep, "SessionService");
    }

    [Fact]
    public async Task OptionalPartsOnlyWarn_AndASuggestionFillsNothing()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await EntryAsync(w, "specializations", "SLP");
        await SendAsync(w.Layla, HttpMethod.Put, $"{Catalog}/medical-diagnoses/{w.World.Catalog.Autism}/links/{speech}", null, HttpStatusCode.OK);
        (Guid time, Guid social) = (await AccommodationAsync(w, "TIME"), await ServiceAsync(w, "SOCIAL"));
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["consultation"] = "Required")));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = time, forAllSubjects = true }));
        JsonElement read = await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));

        Assert.Equal(["NoAccommodation", "NoSupportService", "NoConsultation", "UncoveredSpecialization SLP"], await WarningsAsync());

        await ReadAsync(TryPostAsync(w.Huda, iep, $"suggestions/{Id(Assert.Single(Suggested(read)).GetProperty("suggestion"))}/approve", null));
        Assert.Equal(["NoAccommodation", "NoConsultation", "UncoveredSpecialization SLP"], await WarningsAsync());

        // None of them blocks it, nor does the accommodation that still waits.
        read = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));
        Assert.Equal(("Active", 0, 1), (Text(read, "status"), Accommodations(read).Length, Accommodations(read, "suggested").Length));

        async Task<string[]> WarningsAsync() =>
        [
            .. (await ActivationAsync(w.Huda, iep)).GetProperty("warnings").EnumerateArray().Select(x =>
                IsNull(x, "specialization") ? Text(x, "kind")! : $"{Text(x, "kind")} {Text(x.GetProperty("specialization"), "code")}"),
        ];
    }

    [Fact]
    public async Task ASupervisorActivatesItInOneStep_AndTheCareTeamIsTold()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();
        int toldBefore = (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length;
        Assert.Equal((true, true), (Is(iep, "canActivate"), IsNull(iep, "startDate") && IsNull(iep, "endDate")));
        Assert.False(Is(await OnlyIepAsync(w.Mohamed, w.Student), "canActivate"));

        JsonElement active = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100), version: Version(iep)));

        Assert.Equal(("Active", InDays(0), InDays(100)), (Text(active, "status"), Text(active, "startDate"), Text(active, "endDate")));
        Assert.Equal((true, false, false), (Is(active, "canEdit"), Is(active, "canActivate"), Is(active, "canSwitchTemplate")));
        Assert.Equal("NotStarted", Text(Own(active, "Counts to ten"), "status"));
        JsonElement listed = Assert.Single(await ListIepsAsync(w.Mohamed, w.Student));
        Assert.Equal(("Active", InDays(0), InDays(100)), (Text(listed, "status"), Text(listed, "startDate"), Text(listed, "endDate")));

        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("Activated", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal(
            [
                ("status", "Draft", "Active"), ("startDate", null, InDays(0)), ("endDate", null, InDays(100)),
                ("guardianView", null, "GoalsAndObjectives,Services"),
            ],
            ChangesOf(line));

        // What makes the sessions gets the dates and the session services.
        Assert.Equal(1, await RaisedAsync("IepActivated"));
        string raised = await Factory.ScalarAsync<string>("select content::text from shared.outbox_messages where type like 'Iep.Contracts.Ieps.IepActivated,%'");
        Assert.All([InDays(0), InDays(100), Id(Assert.Single(SessionServices(active))).ToString()], v => Assert.Contains(v, raised, StringComparison.Ordinal));
        await DrainOutboxAsync();
        Assert.Equal(toldBefore + 1, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);

        // A second time it is refused, and the start date stays.
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, TryActivateAsync(w.Huda, iep, InDays(150)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, w.Huda.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/activation")));
        Assert.Equal(active.GetRawText(), (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_ActivateIt_OrSeeWhatStandsInTheWay()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        await AssertOnlySupervisorsAsync(w, iep,
            (HttpMethod.Get, "activation", null), (HttpMethod.Post, "activate", new { endDate = InDays(100), guardianSees = GoalsAndServices }));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryActivateAsync(guardian, iep, InDays(100)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryActivateAsync(w.Layla, iep, InDays(100), version: Version(iep) + 1));

        Assert.Equal("Active", Text(await ReadAsync(TryActivateAsync(w.Layla, iep, InDays(100), version: Version(iep))), "status"));
    }

    [Fact]
    public async Task ForAStudentWhoLeft_ItIsRefused_AndThePageBeforeSaysSo_UntilTheyAreBack()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await WithdrawAsync(w.Ahmed, w.Student);

        // It is named beside what else is missing, and has a refusal of its own.
        Assert.Equal(["StudentLeft", "Placement", "ApprovedObjective", "SessionService"], await MissingAsync());
        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, TryActivateAsync(w.Huda, iep, InDays(100)));
        iep = await ReadyAsync(w, iep);
        Assert.Equal(["StudentLeft"], await MissingAsync());
        foreach (HttpClient supervisor in new[] { w.Huda, w.Layla })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, TryActivateAsync(supervisor, iep, InDays(100)));
        }

        Assert.Equal(("Draft", Version(iep)), (Text(await OnlyIepAsync(w.Huda, w.Student), "status"), Version(await OnlyIepAsync(w.Huda, w.Student))));
        Assert.Equal(0, await RaisedAsync("IepActivated"));

        await SendAsync(w.Ahmed, HttpMethod.Put, $"{Students}/{w.Student}/status", new { status = "Active" }, HttpStatusCode.OK);
        Assert.Empty(await MissingAsync());
        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));

        async Task<string[]> MissingAsync() => Strings(await ActivationAsync(w.Huda, iep), "missing");
    }

    [Fact]
    public async Task TheNextIep_IsNotActivatedForAStudentWhoLeft_AndTheCurrentOneStaysActive()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement current = await ActivateAsync(w, await DraftAsync(w));
        JsonElement next = await ReadyAsync(w, await PrepareNextAsync(w.Huda, current));
        await WithdrawAsync(w.Ahmed, w.Student);

        Assert.Equal(["StudentLeft"], Strings(await ActivationAsync(w.Huda, next), "missing"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, TryActivateNextAsync(w.Huda, next, Id(current), InDays(300)));

        Assert.Equal(["Draft", "Active"], (await ListIepsAsync(w.Huda, w.Student)).Select(i => Text(i, "status")));
        Assert.Equal(0, await RaisedAsync("IepEnded"));
    }

    [Fact]
    public async Task AStudentWhoLeaves_WhileTheActivationWaits_IsSeen()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        // Another change has the IEPs of the student, who is Withdrawn by the time it is done.
        HttpResponseMessage refused = await Factory.SendWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key); update students.students set \"Status\" = 3 where \"Id\" = @student",
            [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student)), ("student", w.Student)], () => TryActivateAsync(w.Huda, iep, InDays(100)));

        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, Task.FromResult(refused));
    }

    [Theory]
    [InlineData("NotEligible")]
    [InlineData("UnderObservation")]
    public async Task WhenTheLastDiagnosisNoLongerSaysEligible_ADraftWarns_AndIsActivatedAllTheSame(string outcome)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        Assert.Empty(await NoLongerEligibleAsync(iep));

        Guid again = await StartAsync(w.Huda, w.Student);
        await ApproveAgainAsync(w.Huda, again, w.World.Catalog.Developmental, outcome);
        await DrainOutboxAsync();

        JsonElement diagnosis = Assert.Single(await NoLongerEligibleAsync(iep)).GetProperty("diagnosis");
        Assert.Equal((again, outcome), (Id(diagnosis), Text(diagnosis, "outcome")));
        Assert.Empty(Strings(await ActivationAsync(w.Huda, iep), "missing"));
        Assert.Empty(await ToldAsync(w.Huda, "iep.eligibility_changed"));

        // So does the next IEP, which has the diagnosis of the current one.
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));
        Assert.Equal("Active", Text(iep, "status"));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        Assert.Equal(again, Id(Assert.Single(await NoLongerEligibleAsync(next)).GetProperty("diagnosis")));

        // Only the last one counts.
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);
        Assert.Empty(await NoLongerEligibleAsync(next));

        async Task<JsonElement[]> NoLongerEligibleAsync(JsonElement draft) =>
        [
            .. (await ActivationAsync(w.Huda, draft)).GetProperty("warnings").EnumerateArray().Where(x => Text(x, "kind") == "NoLongerEligible"),
        ];
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    public async Task AFinishedIep_IsNotActivatedAgain(string status)
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await SetStatusAsync(Id(iep), status);

        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryActivateAsync(w.Huda, iep, InDays(100)));
    }

    [Fact]
    public async Task AStudentWithAnActiveIep_GetsNoSecondOne_NotByTheDatabaseEither()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement active = await ActivateAsync(w, await DraftAsync(w));
        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);
        await DrainOutboxAsync();
        JsonElement draft = (await ListIepsAsync(w.Huda, w.Student)).Single(i => Text(i, "status") == "Draft");
        await ReadyAsync(w, draft);

        JsonElement before = await ActivationAsync(w.Huda, draft);
        Assert.Empty(Strings(before, "missing"));
        Assert.Equal(Id(active), before.GetProperty("activeIepId").GetGuid());
        JsonElement refused = await ReadAsync(TryActivateAsync(w.Huda, draft, InDays(100)), HttpStatusCode.Conflict);
        Assert.Equal(("iep.activation.another_active", Id(active)), (Text(refused, "code"), refused.GetProperty("activeIepId").GetGuid()));

        PostgresException second = await Assert.ThrowsAsync<PostgresException>(() => SetStatusAsync(Id(draft), "Active"));
        Assert.Equal("ux_ieps_one_active", second.ConstraintName);
        Assert.Equal(["Draft", "Active"], (await ListIepsAsync(w.Huda, w.Student)).Select(i => Text(i, "status")));

        // Once the first one ended, there is nothing in the way.
        await SetStatusAsync(Id(active), "Completed");
        await ReadAsync(TryActivateAsync(w.Huda, draft, InDays(100)));
    }

    [Fact]
    public async Task TwoActivationsAtOnce_ActivateItOnce()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryActivateAsync(w.Huda, iep, InDays(100)), () => TryActivateAsync(w.Layla, iep, InDays(150)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftOnly, Task.FromResult(answers[1]));
        JsonElement only = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(("Active", InDays(100)), (Text(only, "status"), Text(only, "endDate")));
        Assert.Equal(1, await RaisedAsync("IepActivated"));
    }

    [Fact]
    public async Task AnEditThatTakesAwayWhatItNeeds_JustBefore_IsSeen()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        string end = UrlOf(Assert.Single(SessionServices(iep)), "/end");

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPostAsync(w.Layla, iep, end, new { endDate = InDays(0) }), () => TryActivateAsync(w.Huda, iep, InDays(100)));

        await ReadAsync(Task.FromResult(answers[0]));
        JsonElement refused = await ReadAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict);
        Assert.Equal((Incomplete, "SessionService"), (Text(refused, "code"), Assert.Single(Strings(refused, "missing"))));
    }

    [Fact]
    public async Task AfterTheActivation_EveryPartIsEditedAsBefore_WithoutANewApproval()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        (Guid time, Guid social, Guid motor) = (await AccommodationAsync(w, "TIME"), await ServiceAsync(w, "SOCIAL"), await ServiceAsync(w, "MOTOR"));
        Guid template = await TemplateAsync(w, "KIDS");
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        // Made after the Draft, which would have started with it.
        Guid range = await AgeRangeAsync(w, "ALL", 0, 1200);
        JsonElement looks = ObjectiveNamed(iep, "LOOKS");
        string service = UrlOf(Assert.Single(SessionServices(iep)));
        Guid entry = Id(Assert.Single(SessionServices(iep)).GetProperty("service"));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;
        await DrainOutboxAsync();
        int told = (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length;

        (HttpMethod Method, string Part, object? Body)[] edits =
        [
            (HttpMethod.Put, "age-range", new { ageRangeId = range }),
            (HttpMethod.Put, "settings", SettingsWith(iep, s => s["graceDays"] = 9)),
            (HttpMethod.Put, $"present-levels/{Id(iep.GetProperty("presentLevel")[0])}", new { strengths = new { ar = "أ" }, needs = new { } }),
            (HttpMethod.Put, "family-priorities", new { text = "النوم" }),
            (HttpMethod.Put, "student-views", new { text = "الرسم" }),
            (HttpMethod.Put, "placement", new { kind = "ResourceRoom" }),
            (HttpMethod.Put, $"objectives/{Id(looks)}/baseline", new { baseline = 4, baselineOn = InDays(0), reason = "أعيد القياس." }),
            (HttpMethod.Post, $"objectives/{Id(looks)}/stop", new { reason = "لم يعد مناسبا." }),
            (HttpMethod.Put, service, Session(entry, null, "Individual", 3, 40)),
            (HttpMethod.Put, $"{service}/total", new { totalSessions = 12 }),
            (HttpMethod.Post, "session-services", Session(motor, w.MohamedId)),
            (HttpMethod.Post, $"{service}/end", new { endDate = InDays(30) }),
            (HttpMethod.Post, "support-services", Support(social, w.MohamedId)),
            (HttpMethod.Put, "medical-support/staff-note", new { text = "حساسية" }),
            (HttpMethod.Put, "medical-support/medications", new { text = "دواء" }),
            (HttpMethod.Post, "accommodations", new { accommodationId = time, forAllSubjects = true }),
            (HttpMethod.Post, "sections", new { section = "FamilyRole" }),
            (HttpMethod.Post, "behaviour-plan", new
            {
                behaviour = "يصرخ", likelyReason = "Attention", strategyIds = new[] { model }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده", whatToDo = "نمدح",
            }),
            (HttpMethod.Put, "transition-plan", new { type = "Work", expectedDate = "2031-01-01" }),
            (HttpMethod.Put, "family-role", new { guidance = "القراءة" }),
            (HttpMethod.Post, "consultations", new { heldOn = InDays(0), participants = "محمد", topic = "النطق" }),
        ];
        foreach ((HttpMethod method, string part, object? body) in edits)
        {
            using HttpResponseMessage answer = await SendVersionedAsync(w.Huda, method, $"{IepUrl(Id(iep))}/{part}", body, null);
            Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{part}: {await answer.Content.ReadAsStringAsync()}");
        }

        // Each has its line in the history, and each told the care team.
        Assert.Equal(lines + edits.Length, (await HistoryAsync(w.Huda, iep)).Length);
        await DrainOutboxAsync();
        JsonElement mine = await GetAsync(w.Mohamed, "/api/v1/notifications/me?pageSize=100");
        Assert.Equal(told + edits.Length, mine.GetProperty("page").GetProperty("items").EnumerateArray().Count(n => Text(n, "templateKey") == ServiceEditedKey));

        // The other length changes only what a next IEP would start with.
        JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => (s["length"], s["lengthMonths"]) = ("Months", 2))));
        Assert.Equal((InDays(0), InDays(200)), (Text(read, "startDate"), Text(read, "endDate")));

        // What only a Draft allows is refused, and a Branch Manager changes nothing.
        using HttpClient sara = await SaraAsync();
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.template_draft_only", TryPutAsync(w.Huda, iep, "template", new { templateId = template }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.ieps.not_draft", TryStartIepAsync(w.Huda, iep));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.remove_draft_only", TryRemoveAsync(w.Huda, iep, ObjectiveNamed(iep, "SAYS")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.services.entry_draft_only", TryPutAsync(w.Huda, iep, service, Session(motor, null, "Individual", 3, 40)));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPutAsync(sara, iep, "placement", new { kind = "FullInclusion" }));
    }

    /// <summary>The page before the activation and the refusal name the same, in this order, and the IEP stays a Draft.</summary>
    private static async Task AssertMissingAsync(SectionWorld w, JsonElement iep, params string[] missing)
    {
        Assert.Equal(missing, Strings(await ActivationAsync(w.Huda, iep), "missing"));
        JsonElement refused = await ReadAsync(TryActivateAsync(w.Huda, iep, "2099-01-01"), HttpStatusCode.Conflict);
        Assert.Equal(Incomplete, Text(refused, "code"));
        Assert.Equal(missing, Strings(refused, "missing"));
        Assert.Equal("Draft", Text(await OnlyIepAsync(w.Huda, w.Student), "status"));
    }
}
