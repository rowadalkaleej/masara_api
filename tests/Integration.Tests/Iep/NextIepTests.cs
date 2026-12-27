using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 85: the next Draft IEP is prepared from the Active one, or comes with a re-diagnosis. What it takes from the IEP before
/// it, what stays behind, and that the current one does not change.</summary>
public sealed class NextIepTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    private const string ActiveOnly = "iep.next_iep.active_only";
    private const string DraftExists = "iep.new_draft.draft_exists";
    private const string StudentLeft = "iep.new_draft.student_left";

    [Fact]
    public async Task TheNextIep_StartsAsTheCurrentOneIs_WithRowsOfItsOwn()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        await TwoObjectivesAsync(w);
        Guid model = await StrategyAsync(w, "MODEL");
        (Guid speech, Guid social, Guid time) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "SOCIAL"), await AccommodationAsync(w, "TIME"));
        JsonElement iep = await DraftAsync(w);

        // Made after the Draft, which would have started with them.
        (Guid kids, Guid range) = (await TemplateAsync(w, "KIDS"), await AgeRangeAsync(w, "ALL", 0, 1200));
        await ReadAsync(TryPutAsync(w.Huda, iep, "age-range", new { ageRangeId = range }));
        iep = await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = kids }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["graceDays"] = 9)));
        await ReadAsync(TryPutAsync(w.Huda, iep, "placement", new { kind = "PartialInclusion", periodsPerWeek = 3, sharedActivities = "الرسم" }));
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Group", 3, 40, endDate: InDays(300)));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(SessionServices(iep)[0], "/total"), new { totalSessions = 12 }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId, outsideCentre: "مركز")));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = time, forAllSubjects = true, note = "10 دقائق" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = "حساسية" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = "دواء" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "student-views", new { text = "الرسم" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-role", new { guidance = "القراءة" }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "behaviour-plan", new
        {
            behaviour = "يصرخ", likelyReason = "Attention", strategyIds = new[] { model }, responsibleId = w.MohamedId, replacementBehaviour = "يرفع يده", whatToDo = "نمدح",
            objectiveId = Id(ObjectiveNamed(iep, "SAYS")),
        }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "transition-plan", new { type = "Work", expectedDate = "2031-01-01" }));
        foreach (string action in new[] { "زيارة", "تدريب" })
        {
            iep = await ReadAsync(TryPostAsync(w.Huda, iep, "transition-plan/actions", new { description = action, responsibleId = w.MohamedId, dueDate = InDays(50) }));
        }

        string visit = $"transition-plan/actions/{Id(ActionsOf(iep).Single(a => Text(a, "description") == "زيارة"))}/done";
        await ReadAsync(TryPutAsync(w.Huda, iep, visit, new { isDone = true }));
        iep = await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));
        await ReadAsync(TryPutAsync(w.Huda, iep, "team-meeting", new { heldOn = InDays(0), attendees = "محمد" }));
        iep = await ReadAsync(TryPostAsync(w.Huda, iep, "consultations", new { heldOn = InDays(0), participants = "محمد", topic = "النطق" }));
        await DrainOutboxAsync();
        int lines = (await HistoryAsync(w.Huda, iep)).Length;
        int told = await EditsToldAsync(w.Mohamed);

        HttpResponseMessage answer = await TryPrepareNextAsync(w.Huda, iep, Version(iep));

        JsonElement next = await ReadAsync(Task.FromResult(answer), HttpStatusCode.Created);
        Assert.Equal((IepUrl(Id(next)), $"\"{Version(next)}\""), (answer.Headers.Location!.ToString(), answer.Headers.ETag!.Tag));
        Assert.Equal(("Draft", InDays(100)), (Text(next, "status"), Text(next, "activateBy")));
        Assert.True(IsNull(next, "startDate") && IsNull(next, "endDate") && IsNull(next, "guardianView") && IsNull(next, "teamMeeting") && IsNull(next, "setUpAt"));
        foreach (string same in new[] { "settings", "ageRange", "template", "placement", "familyPriorities", "studentViews", "educationalDiagnosisId" })
        {
            Assert.Equal(iep.GetProperty(same).GetRawText(), next.GetProperty(same).GetRawText());
        }

        Assert.Equal(["graceDays"], ChangedByHand(next));
        Assert.Equal(Medical(iep).GetRawText(), Medical(next).GetRawText());
        JsonElement service = Assert.Single(SessionServices(next));
        Assert.Equal((speech, w.MohamedId, 3, 40, "Group", InDays(300), 12, true),
            (Id(service.GetProperty("service")), Id(service.GetProperty("provider")), Number(service, "sessionsPerWeek"), Number(service, "sessionMinutes"),
                Text(service, "mode"), Text(service, "endDate"), Number(service, "totalSessions"), Is(service, "isTotalByHand")));
        Assert.Equal(("يشارك في اللعب", "مركز"), (Text(Assert.Single(SupportServices(next)), "goal"), Text(SupportServices(next)[0], "outsideCentre")));
        Assert.Equal("10 دقائق", Text(Assert.Single(Accommodations(next)), "note"));
        Assert.Equal(LevelsOf(iep), LevelsOf(next));
        Assert.Equal("القراءة", Text(SectionOf(next, "familyRole"), "guidance"));
        Assert.True(IsNull(Assert.Single(SectionOf(next, "behaviourPlan").GetProperty("entries").EnumerateArray()), "objective"));
        Assert.Equal(["تدريب"], ActionsOf(next).Select(a => Text(a, "description")));
        Assert.Empty(SectionOf(next, "consultation").GetProperty("entries").EnumerateArray());

        // Nobody has chosen the objectives yet. The point that has none comes along by itself.
        Assert.Empty(ObjectivesOf(next));
        Assert.Equal(["Entry NAME"], Uncovered(next));
        Assert.Equal((Id(iep), "Active", InDays(0)), (Id(next.GetProperty("preparedFrom")), Text(next.GetProperty("preparedFrom"), "status"), Text(next.GetProperty("preparedFrom"), "startDate")));
        Assert.Empty(ToSettle(next));
        Assert.True(Is(next.GetProperty("carriedOver"), "offersObjectives") && IsNull(next.GetProperty("carriedOver"), "objectivesChosenAt"));
        JsonElement line = Assert.Single(await HistoryAsync(w.Huda, next));
        Assert.Equal(("Created", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Contains(("preparedFrom", null, InDays(0)), ChangesOf(line));

        // The current one is as it was, and nobody is told about it. The other Supervisors are told of the Draft.
        JsonElement after = await GetAsync(w.Huda, IepUrl(Id(iep)));
        Assert.Equal(WithoutSteps(iep), WithoutSteps(after));
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);
        await DrainOutboxAsync();
        Assert.Equal(told, await EditsToldAsync(w.Mohamed));
        await AssertWaitingAsync(reem, DraftCreatedKey, waiting: 1, handled: 1);

        // A change on one does not show on the other.
        await ReadAsync(TryPutAsync(w.Huda, next, $"accommodations/{Id(Accommodations(next)[0])}", new { forAllSubjects = true, note = "20 دقيقة" }));
        await ReadAsync(TryPutAsync(w.Huda, next, $"present-levels/{Id(next.GetProperty("presentLevel")[0])}", new { strengths = new { ar = "أ" }, needs = new { } }));
        await ReadAsync(TryPutAsync(w.Huda, next, "placement", new { kind = "ResourceRoom" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "الأكل" }));
        after = await GetAsync(w.Huda, IepUrl(Id(iep)));
        Assert.Equal(("10 دقائق", "PartialInclusion"), (Text(Accommodations(after)[0], "note"), Text(after.GetProperty("placement"), "kind")));
        Assert.Equal(LevelsOf(iep), LevelsOf(after));
        Assert.Equal("النوم", Text(await GetAsync(w.Huda, IepUrl(Id(next))), "familyPriorities"));
    }

    [Fact]
    public async Task WhatIsNoLongerValid_StaysBehindOrNeedsASupervisor_AndTheDraftSaysSo()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        (Guid speech, Guid old, Guid done) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "OLD"), await ServiceAsync(w, "DONE"));
        (Guid time, Guid gone) = (await AccommodationAsync(w, "TIME"), await AccommodationAsync(w, "GONE"));
        JsonElement iep = await DraftAsync(w);
        foreach (Guid entry in new[] { speech, old, done })
        {
            iep = await AddSessionAsync(w.Huda, iep, Session(entry, w.MohamedId));
        }

        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(old, ramiId)));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = time, forAllSubjects = true }));
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = gone, forAllSubjects = true }));
        iep = await ActivateAsync(w, iep);
        await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(SessionServices(iep).Single(s => CodeOf(s) == "DONE"), "/end"), new { endDate = InDays(0) }));
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/services/{old}/deactivate", null, HttpStatusCode.OK);
        await SendAsync(w.Layla, HttpMethod.Post, $"{Catalog}/accommodations/{gone}/deactivate", null, HttpStatusCode.OK);
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);

        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        // Mohamed keeps his name on the service until somebody else is named.
        JsonElement service = Assert.Single(SessionServices(next));
        Assert.Equal(("SPEECH", w.MohamedId), (CodeOf(service), Id(service.GetProperty("provider"))));
        Assert.Empty(SupportServices(next));
        Assert.Equal("Entry TIME", Text(Assert.Single(Accommodations(next)).GetProperty("accommodation"), "nameEn"));
        (string?, string?)[] leftOut =
            [("LeftOutSessionService", "Entry OLD"), ("LeftOutSupportService", "Entry OLD"), ("LeftOutAccommodation", "Entry GONE")];
        Assert.Equal([.. leftOut, ("SessionServiceProvider", "Entry SPEECH")], ToSettle(next));
        Assert.Contains(("leftOutSessionService", "Entry OLD", null), ChangesOf(Assert.Single(await HistoryAsync(w.Huda, next))));

        // What is settled is no longer named. It is for who can settle it.
        next = (await ReadAsync(TryPutAsync(w.Huda, next, UrlOf(service, "/provider"), new { providerId = ramiId }))).GetProperty("iep");
        Assert.Equal(leftOut, ToSettle(next));
        foreach (HttpClient reader in new[] { sara, rami })
        {
            JsonElement read = await GetAsync(reader, IepUrl(Id(next)));
            Assert.True(IsNull(read, "carriedOver"));
            Assert.Equal(Id(iep), Id(read.GetProperty("preparedFrom")));
        }

        // Nothing of it was taken from the current one.
        Assert.Equal(3, SessionServices(await GetAsync(w.Huda, IepUrl(Id(iep)))).Length);
    }

    [Fact]
    public async Task AServiceThatWillHaveEndedWhenTheNextIepStarts_IsNamed_UntilItIsSettled()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid speech, Guid motor, Guid play) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "MOTOR"), await ServiceAsync(w, "PLAY"));
        (Guid after, Guid open) = (await ServiceAsync(w, "AFTER"), await ServiceAsync(w, "OPEN"));
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, endDate: InDays(100)));
        await AddSessionAsync(w.Huda, iep, Session(motor, w.MohamedId, endDate: InDays(50)));
        await AddSessionAsync(w.Huda, iep, Session(after, w.MohamedId, endDate: InDays(101)));
        await AddSessionAsync(w.Huda, iep, Session(open, w.MohamedId));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(play, w.MohamedId, endDate: InDays(100))));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(open, w.MohamedId)));
        iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), InDays(100)));

        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        // They came along at the same moment, so nothing says which is the first.
        Assert.Equal(
            [("SessionServiceEnds", "Entry MOTOR"), ("SessionServiceEnds", "Entry SPEECH"), ("SupportServiceEnds", "Entry PLAY")], ToSettle(next).Order());
        (string first, string second) = (UrlOf(WithCode(SessionServices(next), "SPEECH")), UrlOf(WithCode(SessionServices(next), "MOTOR")));
        JsonElement support = WithCode(SupportServices(next), "PLAY");
        Assert.Equal(
            new[] { Id(WithCode(SessionServices(next), "SPEECH")), Id(WithCode(SessionServices(next), "MOTOR")), Id(support) }.Order(),
            next.GetProperty("carriedOver").GetProperty("toSettle").EnumerateArray().Select(Id).Order());

        // Another date that is still too early settles nothing. A later one does, and so do no date at all and a removal.
        next = await ReadAsync(TryPutAsync(w.Huda, next, first, Session(speech, null, "Individual", 2, 45, endDate: InDays(99))));
        Assert.Equal(3, ToSettle(next).Length);
        next = await ReadAsync(TryPutAsync(w.Huda, next, first, Session(speech, null, "Individual", 2, 45, endDate: InDays(200))));
        Assert.Equal([("SessionServiceEnds", "Entry MOTOR"), ("SupportServiceEnds", "Entry PLAY")], ToSettle(next));
        next = await ReadAsync(TryPutAsync(w.Huda, next, $"support-services/{Id(support)}", Support(play, w.MohamedId)));
        Assert.Equal([("SessionServiceEnds", "Entry MOTOR")], ToSettle(next));
        next = await ReadAsync(TryDeleteAsync(w.Huda, next, second));
        Assert.Empty(ToSettle(next));
    }

    [Fact]
    public async Task OnceTheEarlierIepEnded_AServiceIsNamedFromItsLastDayOn_AndBlocksNothing()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid speech, Guid open) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "OPEN"));
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, endDate: InDays(20)));
        await AddSessionAsync(w.Huda, iep, Session(open, w.MohamedId));
        iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), InDays(100)));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        await ReadAsync(TryPostAsync(w.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(iep, "Counts to ten")) } }));
        (string?, string?)[] named = [("SessionServiceEnds", "Entry SPEECH")];
        Assert.Equal(named, ToSettle(await GetAsync(w.Huda, IepUrl(Id(next)))));

        // The next one can start today by now.
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        Assert.Empty(ToSettle(await GetAsync(w.Huda, IepUrl(Id(next)))));

        // Just after midnight in the branch, where UTC is still on the day before.
        MoveTo(20, 1);
        using HttpClient huda = await LaterAsync("huda");
        Assert.Equal(named, ToSettle(await GetAsync(huda, IepUrl(Id(next)))));
        Assert.Empty(Strings(await ActivationAsync(huda, next), "missing"));
        Assert.Equal("Active", Text(await ReadAsync(TryActivateAsync(huda, next, InDays(100))), "status"));
    }

    [Fact]
    public async Task ItIsPreparedFromAnActiveIepOnly_WithoutADraftBesideIt_AndForAStudentWhoIsThere()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await DraftAsync(w);
        await AssertRefusedAsync(HttpStatusCode.Conflict, ActiveOnly, TryPrepareNextAsync(w.Huda, iep));
        iep = await ActivateAsync(w, iep);
        Assert.True(Is(iep, "canPrepareNext"));
        Assert.Equal([true], await OfferedAsync(w.Huda));
        Assert.Equal([false], await OfferedAsync(w.Mohamed));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPrepareNextAsync(w.Huda, iep, Version(iep) + 1));

        JsonElement next = await PrepareNextAsync(w.Layla, iep);
        JsonElement refused = await ReadAsync(TryPrepareNextAsync(w.Huda, iep), HttpStatusCode.Conflict);
        Assert.Equal((DraftExists, Id(next)), (Text(refused, "code"), refused.GetProperty("draftIepId").GetGuid()));
        Assert.Equal([false, false], await OfferedAsync(w.Huda));
        Assert.Equal(Id(iep), (await ListIepsAsync(w.Mohamed, w.Student))[0].GetProperty("preparedFromId").GetGuid());

        // A cancelled Draft is in nobody's way. The diagnosis is that of the Active one, so there is no other way to a new Draft.
        await ReadAsync(TryCancelIepAsync(w.Huda, next));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.new_draft.diagnosis_in_use", TryMakeDraftAsync(w.Huda, w.Student));
        await WithdrawAsync(w.Ahmed, w.Student);
        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentLeft, TryPrepareNextAsync(w.Huda, iep));
        Assert.Equal([false, false], await OfferedAsync(w.Huda));

        async Task<IReadOnlyList<bool>> OfferedAsync(HttpClient client) => [.. (await ListIepsAsync(client, w.Student)).Select(i => Is(i, "canPrepareNext"))];
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_Prepare_ChooseObjectives_Reopen_OrDelete()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);

        (HttpMethod, string, object?)[] requests =
        [
            (HttpMethod.Post, "next", null), (HttpMethod.Get, "carry-over", null), (HttpMethod.Post, "carry-over", new { objectiveIds = Array.Empty<Guid>() }),
            (HttpMethod.Post, "reopen", new { reason = "خطأ", endDate = InDays(50) }), (HttpMethod.Post, "delete", new { reason = "خطأ" }),
        ];
        await AssertOnlySupervisorsAsync(w, iep, requests);
        foreach ((HttpMethod method, string part, object? body) in requests)
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, SendVersionedAsync(guardian, method, $"{IepUrl(Id(next))}/{part}", body, null));
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, SendVersionedAsync(w.Omar, method, $"{IepUrl(Id(next))}/{part}", body, null));
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, SendVersionedAsync(w.Mohamed, method, $"{IepUrl(Id(next))}/{part}", body, null));
        }

        JsonElement read = await GetAsync(w.Mohamed, IepUrl(Id(next)));
        Assert.All(["canPrepareNext", "canReopen", "canDelete"], can => Assert.False(Is(read, can), can));
    }

    [Fact]
    public async Task AReDiagnosis_GivesTheObjectives_AndTheRestComesFromTheCurrentIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        Guid time = await AccommodationAsync(w, "TIME");
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Huda, iep, "accommodations", new { accommodationId = time, forAllSubjects = true }));
        iep = await ReadAsync(TryPutAsync(w.Huda, iep, "settings", SettingsWith(iep, s => s["graceDays"] = 9)));
        await ReadAsync(TryPutAsync(w.Huda, iep, "family-priorities", new { text = "النوم" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = "حساسية" }));
        iep = await ActivateAsync(w, iep);
        Guid again = await StartAsync(w.Huda, w.Student);
        await ApproveAgainAsync(w.Huda, again, w.World.Catalog.Developmental);
        await DrainOutboxAsync();

        JsonElement next = await GetAsync(w.Huda, IepUrl(Id((await ListIepsAsync(w.Huda, w.Student))[0])));

        Assert.Equal(("Draft", again), (Text(next, "status"), next.GetProperty("educationalDiagnosisId").GetGuid()));
        AssertCarriedOver(next, iep);

        // The new diagnosis has no weak points here, and the settings are those of the template again.
        Assert.Empty(ObjectivesOf(next));
        Assert.Empty(Uncovered(next));
        Assert.Equal(7, next.GetProperty("settings").GetProperty("graceDays").GetInt32());
        Assert.Empty(ChangedByHand(next));
        Assert.True(IsNull(next, "familyPriorities"));
        Assert.False(Is(next.GetProperty("carriedOver"), "offersObjectives"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.carry_over.not_prepared", w.Huda.GetAsync(TestApi.Url($"{IepUrl(Id(next))}/carry-over")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.carry_over.not_prepared",
            TryPostAsync(w.Huda, next, "carry-over", new { objectiveIds = new[] { Id(ObjectiveNamed(iep, "LOOKS")) } }));

        // So does the new Draft after it was cancelled, also once the current one is Completed.
        await ReadAsync(TryCancelIepAsync(w.Huda, next));
        AssertCarriedOver(await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created), iep);
        await ReadAsync(TryCancelIepAsync(w.Huda, (await ListIepsAsync(w.Huda, w.Student))[0]));
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        AssertCarriedOver(await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created), iep);

        static void AssertCarriedOver(JsonElement next, JsonElement iep)
        {
            Assert.Equal(Id(iep), Id(next.GetProperty("preparedFrom")));
            Assert.Equal(iep.GetProperty("placement").GetRawText(), next.GetProperty("placement").GetRawText());
            Assert.Equal(CodeOf(SessionServices(iep)[0]), CodeOf(Assert.Single(SessionServices(next))));
            Assert.Equal("Entry TIME", Text(Assert.Single(Accommodations(next)).GetProperty("accommodation"), "nameEn"));
            Assert.Equal("حساسية", Text(Medical(next), "staffNote"));
        }
    }

    [Fact]
    public async Task AfterACancel_NothingComesFromTheCancelledIep()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ReadAsync(TryCancelIepAsync(w.Huda, iep));

        JsonElement made = await ReadAsync(TryMakeDraftAsync(w.Huda, w.Student), HttpStatusCode.Created);

        Assert.True(IsNull(made, "preparedFrom") && IsNull(made, "carriedOver") && IsNull(made, "placement"));
        Assert.Empty(SessionServices(made));
    }

    [Fact]
    public async Task TwoWhoPrepareAtOnce_MakeOneDraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        HttpResponseMessage[] answers = await InTurnAsync(w, () => TryPrepareNextAsync(w.Huda, iep), () => TryPrepareNextAsync(w.Layla, iep));

        await ReadAsync(Task.FromResult(answers[0]), HttpStatusCode.Created);
        await AssertRefusedAsync(HttpStatusCode.Conflict, DraftExists, Task.FromResult(answers[1]));
        Assert.Equal(["Draft", "Active"], (await ListIepsAsync(w.Huda, w.Student)).Select(i => Text(i, "status")));
    }

    /// <summary>Whichever of the two is first, there is one Draft, and the other way to one leaves it as it is.</summary>
    [Fact]
    public async Task PreparingWhileAReDiagnosisIsDelivered_MakesOneDraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await DrainOutboxAsync();
        Guid again = await StartAsync(w.Huda, w.Student);

        // The approval itself does not wait for the IEPs. Its event does, whoever delivers it.
        HttpResponseMessage[] answers = await InTurnAsync(w, () => TryPrepareNextAsync(w.Huda, iep), ApproveAndDeliverAsync);

        JsonElement next = await ReadAsync(Task.FromResult(answers[0]), HttpStatusCode.Created);
        JsonElement[] ieps = await ListIepsAsync(w.Huda, w.Student);
        Assert.Equal(["Draft", "Active"], ieps.Select(i => Text(i, "status")));
        Assert.Equal(Id(next), Id(ieps[0]));

        async Task<HttpResponseMessage> ApproveAndDeliverAsync()
        {
            await ApproveAgainAsync(w.Huda, again, w.World.Catalog.Developmental);
            await DrainOutboxAsync();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task AReDiagnosisThatIsApprovedWhileANextIepIsPrepared_MakesNoSecondDraft()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement next = await PrepareNextAsync(w.Huda, await ActivateAsync(w, await DraftAsync(w)));

        await ApproveAgainAsync(w.Huda, await StartAsync(w.Huda, w.Student), w.World.Catalog.Developmental);
        await DrainOutboxAsync();

        JsonElement[] ieps = await ListIepsAsync(w.Huda, w.Student);
        Assert.Equal(["Draft", "Active"], ieps.Select(i => Text(i, "status")));
        Assert.Equal((Id(next), Version(next)), (Id(ieps[0]), Version(await GetAsync(w.Huda, IepUrl(Id(next))))));
    }

    private static JsonElement[] ActionsOf(JsonElement iep) => [.. SectionOf(iep, "transitionPlan").GetProperty("actions").EnumerateArray()];

    private static JsonElement WithCode(JsonElement[] services, string code) => services.Single(s => CodeOf(s) == code);

    private static string? CodeOf(JsonElement service) => Text(service.GetProperty("service"), "code");

    private static (string?, string?)[] ToSettle(JsonElement iep) =>
        [.. iep.GetProperty("carriedOver").GetProperty("toSettle").EnumerateArray().Select(s => (Text(s, "kind"), Text(s.GetProperty("name"), "en")))];

    /// <summary>The domain, the strengths and the needs of each present level, without its id.</summary>
    private static string[] LevelsOf(JsonElement iep) =>
    [
        .. iep.GetProperty("presentLevel").EnumerateArray()
            .Select(l => $"{l.GetProperty("domain").GetRawText()} {l.GetProperty("strengths").GetRawText()} {l.GetProperty("needs").GetRawText()}"),
    ];

    /// <summary>Everything that the IEP says of itself. That no other one can be prepared from it any more is about the Draft beside it.</summary>
    private static (string, string)[] WithoutSteps(JsonElement iep) =>
        [.. iep.EnumerateObject().Where(p => p.Name != "canPrepareNext").Select(p => (p.Name, p.Value.GetRawText()))];

    private static async Task<int> EditsToldAsync(HttpClient client) => (await GetAsync(client, "/api/v1/notifications/me?pageSize=100"))
        .GetProperty("page").GetProperty("items").EnumerateArray().Count(n => Text(n, "templateKey") == ServiceEditedKey);
}
