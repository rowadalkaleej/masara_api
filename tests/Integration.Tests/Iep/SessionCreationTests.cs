using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 88: the sessions that an activation makes, and the extra ones.</summary>
public sealed class SessionCreationTests(ApiFactory factory) : SessionTestBase(factory)
{
    [Fact]
    public async Task AnActivation_GivesEachSessionServiceItsSessions_AndADraftHasNone()
    {
        using SectionWorld w = await TuesdayAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        (Guid speech, Guid motor, Guid social) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "MOTOR"), await ServiceAsync(w, "SOCIAL"));
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await AddSessionAsync(w.Huda, iep, Session(speech, ramiId, "Group", sessionsPerWeek: 3, sessionMinutes: 30));
        JsonElement read = await AddSessionAsync(w.Huda, iep, Session(motor, w.MohamedId));
        await ReadAsync(TryTotalAsync(w.Huda, iep, SessionServices(read)[2], 7));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId)));
        Assert.Equal(0, await CountSessionsAsync());

        JsonElement active = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), End));

        // Two weeks of two and of three, and the total that Huda set. The support service has none.
        JsonElement[] services = SessionServices(active);
        Assert.Equal([4, 6, 7], services.Select(s => Number(s, "totalSessions")));
        Assert.Equal([(4, 0, 4), (6, 0, 6), (7, 0, 7)], ServicesIn(await WeekAsync(w.Huda, active)).Select(CountsOf));
        Assert.Equal(17, await CountSessionsAsync());

        JsonElement[] group = await SessionsOfAsync(w.Mohamed, active, services[1]);
        Assert.Equal([1, 2, 3, 4, 5, 6], group.Select(NumberIn));
        Assert.All(group, s =>
        {
            Assert.Equal((6, 30, ramiId), (Number(s, "total"), Number(s, "minutes"), Id(s.GetProperty("provider"))));
            Assert.Equal(("Planned", "Normal", null), (Text(s, "status"), Text(s, "priority"), Text(s, "plannedDate")));
            Assert.Equal("Entry SPEECH", Text(s.GetProperty("service"), "nameEn"));
        });

        // It has a day at most, and nothing of a clock time.
        Assert.Equal(
            [
                "id", "sessionServiceId", "service", "number", "total", "provider", "substitute", "minutes", "plannedDate", "heldDate", "status", "priority",
                "notHeld", "isEnteredLate", "needsRecording", "isUnfinished", "hasWaitingChange", "isHiddenFromGuardian", "isReadByGuardian", "isMine",
                "canStart", "canEnterAsHeld", "canRecord", "canMarkNotHeld", "canSetBack", "canSetSubstitute", "canChange", "canPropose", "canDecide",
                "canSetGuardianView", "version",
            ],
            group[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.iep_sessions where \"RoomId\" is not null"));

        // One line for the act, with how many each service got.
        JsonElement line = (await HistoryAsync(w.Mohamed, active))[0];
        Assert.Equal("Activated", Text(line, "kind"));
        Assert.Equal([("sessions", "0", "4"), ("sessions", "0", "6"), ("sessions", "0", "7")], ChangesOf(line).Where(c => c.Field == "sessions"));
    }

    [Fact]
    public async Task AServiceThatIsAdded_ToAnActiveIep_GetsItsSessionsAtOnce_AndOneThatHasEndedGetsNone()
    {
        using SectionWorld w = await TuesdayAsync();
        Guid motor = await ServiceAsync(w, "MOTOR");
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(motor, w.MohamedId, startDate: "2030-01-01", endDate: Today));
        iep = await ActivateSpeechAsync(w, iep);

        JsonElement read = await AddSessionAsync(w.Huda, iep, Session(motor, w.MohamedId, sessionsPerWeek: 1));

        // MOTOR of the Draft ended on the day of the activation, although one week of it counts.
        Assert.Equal([(4, 4), (2, 2), (2, 0)], SessionServices(read).Zip(ServicesIn(await WeekAsync(w.Huda, iep)))
            .Select(s => (Number(s.First, "totalSessions") ?? -1, CountsOf(s.Second).All)));
        Assert.Contains(("sessions", "0", "2"), ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
    }

    [Fact]
    public async Task TheNextIep_GetsSessionsOfItsOwn_AndTheEarlierOneKeepsItsOwnToRead()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday));
        iep = await ReadAsync(TryAddExtraAsync(w.Huda, iep, service));
        JsonElement next = await PrepareNextAsync(w.Huda, iep);
        next = await ReadAsync(TryPostAsync(w.Huda, next, "carry-over", new { objectiveIds = new[] { Id(Own(iep, "Counts to ten")) } }));
        Assert.Equal((0, 5), (Number(Assert.Single(SessionServices(next)), "extraSessions"), await CountSessionsAsync()));

        next = await ReadAsync(TryActivateNextAsync(w.Huda, next, Id(iep), "2030-01-21"));

        // The extra session was for the earlier one. That one is read only: nobody sets a day or adds one.
        Assert.Equal("1 2", await LineOfAsync(w.Mohamed, next, Assert.Single(SessionServices(next))));
        Assert.Equal($"1@{Wednesday}:NotHeld 2:NotHeld 3:NotHeld 4:NotHeld 5:NotHeld", await LineOfAsync(w.Mohamed, iep, service));
        JsonElement earlier = await WeekAsync(w.Huda, iep);
        Assert.Equal((false, false), (Is(earlier, "canSetDays"), Is(Assert.Single(ServicesIn(earlier)), "canAddSession")));
        JsonElement old = (await SessionsOfAsync(w.Huda, iep, service))[1];
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPlanAsync(w.Huda, old, Thursday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryAddExtraAsync(w.Huda, iep, service));

        // Mohamed's own list has the next one only.
        JsonElement mine = Assert.Single(await ItemsAsync(w.Mohamed, "/api/v1/iep/sessions/mine"));
        Assert.Equal((Id(next), 2), (mine.GetProperty("iepId").GetGuid(), Number(mine, "sessions")));
    }

    [Fact]
    public async Task AnExtraSession_IsPlannedAndUndated_AndTheTotalGoesOnBeingCalculated()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await DrainOutboxAsync();
        int told = (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length;

        JsonElement read = await ReadAsync(TryAddExtraAsync(w.Huda, iep, service, Version(iep)));

        Assert.NotEqual(Version(iep), Version(read));
        Assert.Equal((5, false, 1), TotalOf(read));
        Assert.Equal("1 2 3 4 5", await LineOfAsync(w.Mohamed, iep, service));
        JsonElement line = (await HistoryAsync(w.Mohamed, iep))[0];
        Assert.Equal(("ExtraSessionAdded", "huda"), (Text(line, "kind"), NameOf(line.GetProperty("by"))));
        Assert.Equal([("extraSessions", null, "1"), ("sessions", "4", "5")], ChangesOf(line));
        await DrainOutboxAsync();
        Assert.Equal(told + 1, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryAddExtraAsync(w.Huda, iep, service, Version(iep)));

        // Another number of sessions per week is counted anew, and the extra one stays beside it.
        read = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(Id(service.GetProperty("service")), null, "Individual", 3, 45)));
        Assert.Equal((7, false, 1), TotalOf(read));

        // A total by hand has it in it, and grows itself.
        read = await ReadAsync(TryTotalAsync(w.Huda, iep, service, 6));
        Assert.Equal((6, true, 0), TotalOf(read));
        read = await ReadAsync(TryAddExtraAsync(w.Layla, iep, service));
        Assert.Equal((7, true, 0), TotalOf(read));
        read = await ReadAsync(TryTotalAsync(w.Huda, iep, service, null));
        Assert.Equal((6, false, 0), TotalOf(read));
        Assert.Equal("1 2 3 4 5 6", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task AnExtraSession_IsRefused_OnADraft_OnAServiceThatEnded_AndAtTheMostThatAServiceCanHave()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await DraftAsync(w);
        Guid speech = await ServiceAsync(w, "SPEECH");
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Group"));
        JsonElement[] services = SessionServices(iep);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.active_only", TryAddExtraAsync(w.Huda, iep, services[0]));
        await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), End));

        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found",
            TryPostAsync(w.Huda, iep, $"session-services/{Guid.CreateVersion7()}/sessions", null));
        await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(services[1], "/end"), new { endDate = Today }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.services.ended", TryAddExtraAsync(w.Huda, iep, services[1]));
        await ReadAsync(TryTotalAsync(w.Huda, iep, services[0], 10_000));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.at_limit", TryAddExtraAsync(w.Huda, iep, services[0]));
        Assert.Equal(10_000, CountsOf(ServicesIn(await WeekAsync(w.Huda, iep))[0]).All);
    }

    [Fact]
    public async Task OnlyASupervisorOfTheBranch_AndTheHeadSupervisor_AddOne()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));

        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Post, UrlOf(service, "/sessions"), null));

        Assert.False(Is(ServicesIn(await WeekAsync(w.Mohamed, iep))[0], "canAddSession"));
        Assert.True(Is(ServicesIn(await WeekAsync(w.Huda, iep))[0], "canAddSession"));
        Assert.Equal(4, await CountSessionsAsync());
        await ReadAsync(TryAddExtraAsync(w.Layla, iep, service));
        Assert.Equal(5, await CountSessionsAsync());
    }

    [Fact]
    public async Task AfterAMove_TheSupervisorOfTheNewBranch_ActivatesAndAddsOne_AndTheOneOfTheOldBranchDoesNot()
    {
        using SectionWorld w = await TuesdayAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await AddSessionAsync(w.Huda, await DraftAsync(w), Session(speech, w.MohamedId));
        JsonElement active = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), End));
        JsonElement service = Assert.Single(SessionServices(active));

        await MoveBranchAsync(w);

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryAddExtraAsync(w.Huda, iep, service));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, w.Mohamed.GetAsync(TestApi.Url(SessionsUrl(iep))));
        await ReadAsync(TryAddExtraAsync(w.Omar, iep, service));
        Assert.Equal((5, 0, 5), CountsOf(Assert.Single(ServicesIn(await WeekAsync(w.Omar, iep)))));
    }

    [Fact]
    public async Task OfTwoWhoAddOneAtOnce_BothAreAdded_EachWithANumberOfItsOwn()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));

        HttpResponseMessage[] answers = await InTurnAsync(w, () => TryAddExtraAsync(w.Huda, iep, service), () => TryAddExtraAsync(w.Layla, iep, service));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal((6, false, 2), TotalOf(await OnlyIepAsync(w.Huda, w.Student)));
        Assert.Equal("1 2 3 4 5 6", await LineOfAsync(w.Huda, iep, service));

        // Over the version that both of them know, only the first one is.
        uint version = Version(await OnlyIepAsync(w.Huda, w.Student));
        answers = await InTurnAsync(w, () => TryAddExtraAsync(w.Huda, iep, service, version), () => TryAddExtraAsync(w.Layla, iep, service, version));
        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
    }

    private static (int? Total, bool ByHand, int? Extra) TotalOf(JsonElement iep) =>
        (Number(SessionServices(iep)[0], "totalSessions"), Is(SessionServices(iep)[0], "isTotalByHand"), Number(SessionServices(iep)[0], "extraSessions"));
}
