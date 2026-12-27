using System.Net;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 80: the session services of an IEP, their total and their provider.</summary>
public sealed class SessionServiceTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string ReassignKey = "iep.objectives_to_reassign";

    [Theory]
    [InlineData("Draft")]
    [InlineData("Active")]
    public async Task ASupervisorAddsASessionService_WithTheDefaultsOfTheCatalog(string status)
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), status);

        JsonElement changed = await ReadAsync(TryPostAsync(w.Huda, iep, "session-services", Session(speech, w.MohamedId)));

        JsonElement service = Assert.Single(SessionServices(changed));
        Assert.Equal(("Entry SPEECH", w.MohamedId), (Text(service.GetProperty("service"), "nameEn"), Id(service.GetProperty("provider"))));
        Assert.Equal((2, 45), (Number(service, "sessionsPerWeek"), Number(service, "sessionMinutes")));
        Assert.Equal(("Individual", "Both"), (Text(service, "mode"), Text(service, "offeredMode")));

        // Its dates are those of the IEP. A Draft has none, so there is no total. The Active one has 29 weeks, the last of them a part of one.
        Assert.All(["startDate", "endDate"], property => Assert.True(IsNull(service, property)));
        Assert.Equal(status == "Draft" ? null : 58, Number(service, "totalSessions"));
        Assert.Equal((false, false), (Is(service, "isTotalByHand"), Is(service, "hasEnded")));
        Assert.False(service.TryGetProperty("place", out _));

        // The Head Supervisor does the same, and every reader sees it.
        await AddSessionAsync(w.Layla, iep, Session(speech, w.MohamedId, "Group", sessionsPerWeek: 1, sessionMinutes: 30));
        JsonElement read = await OnlyIepAsync(w.Mohamed, w.Student);
        Assert.Equal([("Individual", 2, 45), ("Group", 1, 30)],
            SessionServices(read).Select(s => (Text(s, "mode"), Number(s, "sessionsPerWeek"), Number(s, "sessionMinutes"))));

        JsonElement[] history = await HistoryAsync(w.Mohamed, iep);
        Assert.Equal([("SessionServiceAdded", "layla"), ("SessionServiceAdded", "huda")],
            history.Take(2).Select(h => (Text(h, "kind"), Text(h.GetProperty("by"), "fullName"))));
        Assert.Contains(("sessionsPerWeek", null, "2"), ChangesOf(history[1]));

        // Each line has the service as its subject, so no line repeats its name.
        Assert.DoesNotContain(ChangesOf(history[1]), c => c.Field == "service");
        Assert.All(history[1].GetProperty("changes").EnumerateArray(), c =>
            Assert.StartsWith("Entry SPEECH (", Text(c.GetProperty("of"), "en"), StringComparison.Ordinal));
        await DrainOutboxAsync();
        Assert.Equal(2, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
        Assert.Equal(2, await RaisedAsync("IepServiceAdded"));
    }

    [Fact]
    public async Task WhatTheEntrySaysAboutIndividualOrGroup_IsRespected()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid individual = await ServiceAsync(w, "ONE", "Individual");
        Guid group = await ServiceAsync(w, "MANY", "Group");
        Guid both = await ServiceAsync(w, "BOTH");
        JsonElement iep = await DraftAsync(w);

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.mode_not_offered",
            TryPostAsync(w.Huda, iep, "session-services", Session(individual, w.MohamedId, "Group")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.mode_not_offered",
            TryPostAsync(w.Huda, iep, "session-services", Session(group, w.MohamedId)));
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "session-services", Session(both, w.MohamedId, mode: null)), "mode");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "session-services", Session(both, w.MohamedId, mode: "Both")), "mode");

        // With only one way there is nothing to say.
        await AddSessionAsync(w.Huda, iep, Session(individual, w.MohamedId, mode: null));
        JsonElement changed = await AddSessionAsync(w.Huda, iep, Session(group, w.MohamedId, mode: null));
        Assert.Equal(["Individual", "Group"], SessionServices(changed).Select(s => Text(s, "mode")));

        // Later it stays what the entry said when it was picked.
        JsonElement one = SessionServices(changed)[0];
        await EditEntryAsync(w, $"{Catalog}/services/{individual}", a => a["mode"] = "Both");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.mode_not_offered",
            TryPutAsync(w.Huda, iep, UrlOf(one), Session(individual, null, "Group", 2, 45)));
    }

    [Fact]
    public async Task AServiceWithoutDefaults_IsAddedAsASessionService_OnceItsNumbersAreGiven()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid psychology = await ServiceAsync(w, "PSYCH-SUPPORT", "Individual", sessionMinutes: null);
        JsonElement iep = await DraftAsync(w);

        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "session-services", Session(psychology, w.MohamedId)), "sessionsPerWeek", "sessionMinutes");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "session-services", Session(psychology, w.MohamedId, "Individual", 0, 4)), "sessionsPerWeek", "sessionMinutes");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, "session-services", new { }), "serviceId", "providerId");
        JsonElement changed = await AddSessionAsync(w.Huda, iep, Session(psychology, w.MohamedId, "Individual", 1, 30));
        Assert.Equal((1, 30), (Number(SessionServices(changed)[0], "sessionsPerWeek"), Number(SessionServices(changed)[0], "sessionMinutes")));
    }

    [Fact]
    public async Task TheProviderIsOnTheCareTeam_AndTwoOfThemShareTheSameService()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await Factory.UserIdAsync("rami@masara.test");
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);

        foreach (Guid other in new[] { ramiId, await HudaIdAsync(), Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.provider_not_on_care_team",
                TryPostAsync(w.Huda, iep, "session-services", Session(speech, other)));
        }

        await JoinCareTeamAsync(w.World, "rami@masara.test");
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, sessionsPerWeek: 3));
        JsonElement changed = await AddSessionAsync(w.Huda, iep, Session(speech, ramiId, sessionsPerWeek: 1));

        Assert.Equal([(w.MohamedId, speech, 3), (ramiId, speech, 1)], SessionServices(changed).Select(s =>
            (Id(s.GetProperty("provider")), Id(s.GetProperty("service")), Number(s, "sessionsPerWeek") ?? 0)));
    }

    /// <summary>With two sessions a week. A part of a week counts as a whole one.</summary>
    [Theory]
    [InlineData("2030-01-01", "2030-01-01", 2)]
    [InlineData("2030-01-01", "2030-01-07", 2)]
    [InlineData("2030-01-01", "2030-01-08", 4)]
    [InlineData("2030-01-01", "2030-03-31", 26)]
    [InlineData("2030-01-01", null, null)]
    [InlineData(null, "2030-01-08", null)]
    public async Task TheTotal_IsSessionsPerWeekTimesWeeks_OnceBothDatesAreKnown(string? start, string? end, int? total)
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement changed = await AddSessionAsync(w.Huda, await DraftAsync(w), Session(speech, w.MohamedId, startDate: start, endDate: end));

        JsonElement service = Assert.Single(SessionServices(changed));
        Assert.Equal((total, false), (Number(service, "totalSessions"), Is(service, "isTotalByHand")));
    }

    [Fact]
    public async Task ATotalSetByHand_StaysWhenTheServiceChanges_UntilItIsCleared()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        JsonElement service = Assert.Single(SessionServices(
            await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-01-01", endDate: "2030-01-14"))));
        Assert.Equal((4, false), (Number(service, "totalSessions"), Is(service, "isTotalByHand")));

        JsonElement changed = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/total"), new { totalSessions = 3 }));
        Assert.Equal((3, true), TotalOf(changed));
        changed = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(speech, null, "Individual", 5, 45, "2030-01-01", "2030-02-28")));
        Assert.Equal((3, true), TotalOf(changed));
        Assert.Equal((5, "2030-02-28"), (Number(SessionServices(changed)[0], "sessionsPerWeek"), Text(SessionServices(changed)[0], "endDate")));

        // 59 days are 9 weeks.
        changed = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/total"), new { totalSessions = (int?)null }));
        Assert.Equal((45, false), TotalOf(changed));

        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/total"), new { totalSessions = 0 }), "totalSessions");
        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal([("totalByHand", "3", null)], ChangesOf(history[0]));
        Assert.Equal([("sessionsPerWeek", "2", "5"), ("endDate", "2030-01-14", "2030-02-28")], ChangesOf(history[1]));
        Assert.Contains("Entry SPEECH", Text(history[1].GetProperty("changes")[0].GetProperty("of"), "en"), StringComparison.Ordinal);
        Assert.Equal(3, await RaisedAsync("IepServiceChanged"));

        static (int? Total, bool ByHand) TotalOf(JsonElement iep) =>
            (Number(SessionServices(iep)[0], "totalSessions"), Is(SessionServices(iep)[0], "isTotalByHand"));
    }

    [Fact]
    public async Task AServiceThatStops_GetsAnEndDate_AndIsNeverDeleted()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        JsonElement service = Assert.Single(SessionServices(await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: InDays(-20)))));

        using HttpResponseMessage deleted = await w.Huda.DeleteAsync(TestApi.Url($"{IepUrl(Id(iep))}/{UrlOf(service)}"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleted.StatusCode);
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/end"), new { }), "endDate");
        await AssertInvalidAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/end"), new { endDate = InDays(-21) }), "endDate");

        // It runs until its last day comes.
        JsonElement changed = await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/end"), new { endDate = InDays(3) }));
        Assert.False(Is(Assert.Single(SessionServices(changed)), "hasEnded"));
        changed = await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/end"), new { endDate = InDays(0) }));
        service = Assert.Single(SessionServices(changed));
        Assert.Equal((InDays(0), true), (Text(service, "endDate"), Is(service, "hasEnded")));

        // Every reader still sees it, after the ones that run. It gets no other provider.
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Group"));
        Assert.Equal([("Group", false), ("Individual", true)],
            SessionServices(await OnlyIepAsync(w.Mohamed, w.Student)).Select(s => (Text(s, "mode"), Is(s, "hasEnded"))));
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.services.ended",
            TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"), new { providerId = await JoinCareTeamAsync(w.World, "rami@masara.test") }));
        Assert.Equal(2, (await HistoryAsync(w.Huda, iep)).Count(h => Text(h, "kind") == "SessionServiceEnded"));
        Assert.Equal(2, await RaisedAsync("IepServiceEnded"));

        // An end by mistake is taken back with the other values.
        changed = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(speech, null, "Individual", 2, 45)));
        Assert.All(SessionServices(changed), s => Assert.False(Is(s, "hasEnded")));
    }

    [Fact]
    public async Task OnADraftEverythingOfAServiceCanBeCorrected_OnAnActiveIepNotWhichServiceItIs()
    {
        using SectionWorld w = await SectionWorldAsync();
        (Guid speech, Guid motor, Guid hidden) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "MOTOR", "Group"), await ServiceAsync(w, "HIDDEN", linked: false));
        JsonElement iep = await DraftAsync(w);
        JsonElement service = Assert.Single(SessionServices(await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId))));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.not_offered",
            TryPutAsync(w.Huda, iep, UrlOf(service), Session(hidden, null, "Group", 1, 20)));
        JsonElement changed = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(motor, null, "Group", 1, 20)));
        Assert.Equal((motor, "Group"), (Id(Assert.Single(SessionServices(changed)).GetProperty("service")), Text(SessionServices(changed)[0], "mode")));

        await ActivateAsync(w, iep);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.services.entry_draft_only",
            TryPutAsync(w.Huda, iep, UrlOf(service), Session(speech, null, "Group", 1, 20)));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(motor, null, "Group", 2, 20)));
        await AssertInvalidAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(motor, null, "Group")), "sessionsPerWeek", "sessionMinutes");
        await AssertInvalidAsync(
            TryPutAsync(w.Huda, iep, UrlOf(service), Session(motor, null, "Group", 2, 20, "2030-01-02", "2030-01-01")), "endDate");
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found",
            TryPutAsync(w.Huda, iep, $"session-services/{Guid.CreateVersion7()}", Session(motor, null, "Group", 2, 20)));
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_SetTheSessionServices()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        JsonElement service = Assert.Single(SessionServices(await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId))));

        (HttpMethod Method, string Part, object? Body)[] requests =
        [
            (HttpMethod.Post, "session-services", Session(speech, w.MohamedId)),
            (HttpMethod.Put, UrlOf(service), Session(speech, null, "Group", 1, 20)),
            (HttpMethod.Put, UrlOf(service, "/total"), new { totalSessions = 5 }),
            (HttpMethod.Put, UrlOf(service, "/provider"), new { providerId = w.MohamedId }),
            (HttpMethod.Post, UrlOf(service, "/end"), new { endDate = InDays(0) }),
        ];
        await AssertOnlySupervisorsAsync(w, iep, requests);

        await SetStatusAsync(Id(iep), "Completed");
        foreach ((HttpMethod method, string part, object? body) in requests)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, SendVersionedAsync(w.Huda, method, $"{IepUrl(Id(iep))}/{part}", body, null));
        }

        Assert.Equal(2, (await HistoryAsync(w.Huda, iep)).Length);
    }

    [Fact]
    public async Task AnotherProvider_IsSavedAtOnce_AndTheAnswerAsksWhoTakesOverTheObjectives()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        using HttpClient reem = await StaffAsync(w.Ahmed, "reem", Supervisor, Riyadh);
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words]);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        JsonElement service = Assert.Single(SessionServices(await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId))));
        Guid ramiId = await Factory.UserIdAsync("rami@masara.test");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.services.provider_not_on_care_team",
            TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"), new { providerId = ramiId }));
        await JoinCareTeamAsync(w.World, "rami@masara.test");

        // Nobody is named: the change stands, and the objectives stay where they are.
        JsonElement answer = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"), new { providerId = ramiId }));
        Assert.Equal(ramiId, Id(Assert.Single(SessionServices(answer.GetProperty("iep"))).GetProperty("provider")));
        Assert.Equal(w.MohamedId, Id(answer.GetProperty("previousProvider")));
        JsonElement[] left = [.. answer.GetProperty("objectivesOfPrevious").EnumerateArray()];
        Assert.Equal(["Entry LOOKS", "Entry SAYS"], left.Select(o => Text(o.GetProperty("performance"), "en")));
        Assert.All(ObjectivesOf(answer.GetProperty("iep")), o => Assert.Equal(w.MohamedId, Id(o.GetProperty("responsible"))));

        // The Supervisors are waited for from the moment Mohamed leaves until the last objective has somebody else.
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        await DrainOutboxAsync();
        Assert.True(IsNull(Assert.Single(await ToldAsync(reem, ReassignKey)), "handledAt"));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.objectives.responsible_without_access", TryTakeOverAsync(left[0], w.MohamedId));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found", TryTakeOverAsync(answer.GetProperty("iep"), ramiId));
        answer = await ReadAsync(TryTakeOverAsync(left[0], ramiId));
        Assert.True(IsNull(answer, "previousProvider"));
        await DrainOutboxAsync();
        Assert.True(IsNull(Assert.Single(await ToldAsync(reem, ReassignKey)), "handledAt"));

        answer = await ReadAsync(TryTakeOverAsync(left[1], ramiId));
        await DrainOutboxAsync();
        Assert.All(ObjectivesOf(answer.GetProperty("iep")), o => Assert.Equal(ramiId, Id(o.GetProperty("responsible"))));
        Assert.False(IsNull(Assert.Single(await ToldAsync(reem, ReassignKey)), "handledAt"));

        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal(["ResponsibleChanged", "ResponsibleChanged", "ServiceProviderChanged"], history.Take(3).Select(h => Text(h, "kind")));
        Assert.Equal("provider", Assert.Single(ChangesOf(history[2])).Field);
        Assert.Equal(("responsible", "rami"), (ChangesOf(history[0])[0].Field, ChangesOf(history[0])[0].After));
        Assert.Equal(1, await RaisedAsync("IepServiceProviderChanged"));

        Task<HttpResponseMessage> TryTakeOverAsync(JsonElement objective, Guid responsible) => TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"),
            new { providerId = ramiId, takenOver = new[] { new { objectiveId = Id(objective), responsibleId = responsible } } });
    }

    [Fact]
    public async Task WhoTakesOver_CanBeNamedWithTheNewProvider()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words]);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement service = Assert.Single(SessionServices(await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId))));
        Guid looks = Id(ObjectivesOf(iep).Single(o => Text(o.GetProperty("performance"), "en") == "Entry LOOKS"));

        JsonElement answer = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"),
            new { providerId = ramiId, takenOver = new[] { new { objectiveId = looks, responsibleId = ramiId } } }));

        JsonElement left = Assert.Single(answer.GetProperty("objectivesOfPrevious").EnumerateArray());
        Assert.Equal("Entry SAYS", Text(left.GetProperty("performance"), "en"));
        Assert.Equal(["provider", "responsible"], ChangesOf((await HistoryAsync(w.Huda, iep))[0]).Select(c => c.Field));
    }

    [Fact]
    public async Task TheIepWarns_OfWhoIsResponsibleForObjectives_AndHasNoSessionServiceThatRuns()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        Assert.Equal([w.MohamedId], Warned(iep));

        JsonElement changed = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        Assert.Empty(Warned(changed));
        changed = await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(SessionServices(changed)[0], "/end"), new { endDate = InDays(0) }));
        Assert.Equal([w.MohamedId], Warned(changed));

        // Nobody can act on it any more.
        await SetStatusAsync(Id(iep), "Completed");
        Assert.Empty(Warned(await OnlyIepAsync(w.Huda, w.Student)));
    }

    [Fact]
    public async Task OnlyObjectivesThatAreStillWorkedOn_AreAskedFor_AndTakenOver()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid goal = await GoalAsync(w);
        await ObjectiveAsync(w, "LOOKS", goal, [w.Entries.Eye]);
        await ObjectiveAsync(w, "SAYS", goal, [w.Entries.Words]);
        await ObjectiveAsync(w, "CALLS", goal, [w.Entries.Name]);
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");

        // Mohamed is responsible for all of them: CALLS is removed and its point gets a Pending one, LOOKS is stopped and SAYS mastered.
        iep = await ReadAsync(TryRemoveAsync(w.Mohamed, iep, ObjectiveNamed(iep, "CALLS")));
        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        string provider = UrlOf(Assert.Single(SessionServices(iep)), "/provider");
        iep = await ActivateAsync(w, iep);
        (JsonElement looks, JsonElement says) = (ObjectiveNamed(iep, "LOOKS"), ObjectiveNamed(iep, "SAYS"));
        await ReadAsync(TryStopAsync(w.Huda, iep, looks));
        await Factory.ExecuteAsync("update iep.iep_objectives set \"Status\" = 'Mastered' where \"Id\" = @id", ("id", Id(says)));

        // A closed one is refused, and nothing of the request is saved.
        foreach (JsonElement closed in new[] { looks, says })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.read_only", TryPutAsync(w.Huda, iep, provider,
                new { providerId = ramiId, takenOver = new[] { TakenOver(Own(iep), ramiId), TakenOver(closed, ramiId) } }));
        }

        iep = await OnlyIepAsync(w.Huda, w.Student);
        Assert.Equal(w.MohamedId, Id(Assert.Single(SessionServices(iep)).GetProperty("provider")));
        Assert.Equal(w.MohamedId, Id(Own(iep).GetProperty("responsible")));

        JsonElement answer = await ReadAsync(TryPutAsync(w.Huda, iep, provider, new { providerId = ramiId }));
        JsonElement left = Assert.Single(answer.GetProperty("objectivesOfPrevious").EnumerateArray());
        Assert.Equal((Id(Own(iep)), "Tells a story"), (Id(left), Text(left.GetProperty("performance"), "en")));

        // A Pending one is taken over like any other, and stays Pending.
        answer = await ReadAsync(TryPutAsync(w.Huda, iep, provider, new { providerId = ramiId, takenOver = new[] { TakenOver(left, ramiId) } }));
        JsonElement own = Own(answer.GetProperty("iep"));
        Assert.Equal((ramiId, true), (Id(own.GetProperty("responsible")), Is(own, "isPending")));

        // It reads in the history as when the objective is given to somebody by itself.
        await ReadAsync(TryGiveToAsync(w.Huda, iep, own, w.MohamedId));
        JsonElement[] history = await HistoryAsync(w.Huda, iep);
        Assert.Equal(("ResponsibleChanged", "ResponsibleChanged"), (Text(history[0], "kind"), Text(history[1], "kind")));
        (JsonElement given, JsonElement takenOver) = (Assert.Single(history[0].GetProperty("changes").EnumerateArray()), Assert.Single(history[1].GetProperty("changes").EnumerateArray()));
        Assert.Equal(("responsible", "responsible"), (Text(given, "field"), Text(takenOver, "field")));
        Assert.Equal(given.GetProperty("of").GetRawText(), takenOver.GetProperty("of").GetRawText());
        Assert.Equal((given.GetProperty("before").GetRawText(), given.GetProperty("after").GetRawText()),
            (takenOver.GetProperty("after").GetRawText(), takenOver.GetProperty("before").GetRawText()));

        static object TakenOver(JsonElement objective, Guid responsible) => new { objectiveId = Id(objective), responsibleId = responsible };
    }

    [Fact]
    public async Task TheWarning_GoesByTheObjectivesThatAreStillWorkedOn()
    {
        using SectionWorld w = await SectionWorldAsync();
        await ObjectiveAsync(w, "LOOKS", await GoalAsync(w), [w.Entries.Eye]);
        JsonElement iep = await DraftAsync(w);
        await SetStatusAsync(Id(iep), "Active");
        Assert.Equal([w.MohamedId], Warned(await OnlyIepAsync(w.Huda, w.Student)));

        iep = await ReadAsync(TryStopAsync(w.Huda, iep, ObjectiveNamed(iep, "LOOKS")));
        Assert.Empty(Warned(iep));

        iep = await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        Assert.Equal([w.MohamedId], Warned(iep));
        iep = await ReadAsync(TryRemoveAsync(w.Mohamed, iep, Own(iep)));
        Assert.Empty(Warned(iep));
    }

    [Fact]
    public async Task OfTwoChangesAtOnce_TheSecondIsRefused_AndWhatChangesNothingIsNoEdit()
    {
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await AddSessionAsync(w.Huda, await DraftAsync(w), Session(speech, w.MohamedId));
        JsonElement service = Assert.Single(SessionServices(iep));
        JsonElement same = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(speech, null, "Individual", 2, 45), Version(iep)));
        Assert.Equal(Version(iep), Version(same));

        HttpResponseMessage[] answers = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key("iep.student_ieps", w.Student))],
            () => TryPutAsync(w.Huda, iep, UrlOf(service), Session(speech, null, "Individual", 3, 45), Version(iep)),
            () => TryPutAsync(w.Layla, iep, UrlOf(service), Session(speech, null, "Individual", 4, 45), Version(iep)));

        JsonElement first = await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
        Assert.Equal(3, Number(SessionServices(first)[0], "sessionsPerWeek"));
        Assert.Equal(3, (await HistoryAsync(w.Huda, iep)).Length);
    }

    private static Guid[] Warned(JsonElement iep) => [.. ListOf(iep, "responsibleWithoutService").Select(Id)];
}
