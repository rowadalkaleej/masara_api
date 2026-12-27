using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 89: the start of a session, who may start it, and undoing it.</summary>
public sealed class SessionStartTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string AlreadyStarted = "iep.sessions.already_started";
    private const string NotDraft = "iep.sessions.not_draft";
    private const string HasRecord = "iep.sessions.has_record";

    [Fact]
    public async Task TheProviderStartsASessionWithoutADay_AndItIsADraftThatRuns_WithTheirObjectivesOnTheBoard()
    {
        using Recording r = await RecordingAsync();
        await DrainOutboxAsync();
        JsonElement before = await OnlyIepAsync(r.Huda, r.World.Student);
        int told = (await ToldAsync(r.Huda, ServiceEditedKey)).Length;
        JsonElement planned = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.Equal((true, false, false), (Is(planned, "canStart"), Is(planned, "canRecord"), Is(planned, "isContentHidden")));
        Assert.True(IsNull(planned, "missing") && IsNull(planned, "heldDate") && IsNull(planned, "recordedBy"));

        JsonElement draft = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0], Version(planned)));

        Assert.Equal(("Draft", null, Today, 45), (Text(draft, "status"), Text(draft, "plannedDate"), Text(draft, "heldDate"), Number(draft, "actualMinutes")));
        Assert.InRange(draft.GetProperty("runningSince").GetDateTimeOffset(), InRiyadh.AddMinutes(-5), InRiyadh);
        Assert.Equal((r.World.MohamedId, 1, 4), (Id(draft.GetProperty("recordedBy")), NumberIn(draft), Number(draft, "total")));
        Assert.Equal((r.World.Student, Id(r.Iep), Today),
            (Id(draft.GetProperty("student")), Id(draft.GetProperty("iep")), Text(draft.GetProperty("iep"), "startDate")));
        Assert.Equal(["Result"], MissingIn(draft));
        Assert.Equal((false, true, true, true, false),
            (Is(draft, "canStart"), Is(draft, "canUndoStart"), Is(draft, "canRecord"), Is(draft, "canSign"), Is(draft, "canComplete")));
        Assert.NotEqual(Version(planned), Version(draft));
        JsonElement read = await ReadSessionAsync(r.Mohamed, draft);
        Assert.Equal((Version(draft), "Draft", BoardOf(draft)), (Version(read), Text(read, "status"), BoardOf(read)));

        // The cards have what it takes to record them.
        Assert.Equal($"{Answers}:-, {Looks}:-, {Says}:-", BoardOf(draft));
        JsonElement says = Card(draft, Says);
        Assert.Equal(("Quantity", 12.5m, "HigherIsBetter", "NotStarted"),
            (Text(says, "measurementType"), NumberOf(says, "target"), Text(says, "direction"), Text(says, "status")));
        Assert.Equal(("كلمة", "words"), Both(says.GetProperty("unit")));
        Assert.Equal((10, r.World.MohamedId), (Number(Card(draft, Answers), "trials"), Id(says.GetProperty("responsible"))));

        // A line in the history of the IEP, and no edit of it.
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal(("SessionStarted", r.World.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("status", "Planned", "Draft")], ChangesOf(line));
        string of = Text(line.GetProperty("changes")[0].GetProperty("of"), "en")!;
        Assert.True(of.StartsWith("Entry SPEECH (", StringComparison.Ordinal) && of.EndsWith("), 1", StringComparison.Ordinal), of);
        await DrainOutboxAsync();
        JsonElement after = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal(WithoutUnfinished(before), WithoutUnfinished(after));
        JsonElement unfinished = Assert.Single(after.GetProperty("ending").GetProperty("unfinished").EnumerateArray());
        Assert.Equal(("DraftSession", Id(draft)), (Text(unfinished, "kind"), Id(unfinished)));
        Assert.Equal(told, (await ToldAsync(r.Huda, ServiceEditedKey)).Length);
    }

    /// <summary>All that the IEP says, but for what nobody has finished on it: a Draft is that.</summary>
    private static string WithoutUnfinished(JsonElement iep)
    {
        JsonNode all = JsonNode.Parse(iep.GetRawText())!;
        Assert.True(all["ending"]!.AsObject().Remove("unfinished"));
        return all.ToJsonString();
    }

    [Fact]
    public async Task TheHeldDate_IsThePlannedDate_OrTodayWhenThatIsStillToCome_AndThePlannedDateStays()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, NextSunday), (3, Thursday));
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();

        JsonElement late = await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        JsonElement early = await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        JsonElement onTime = await ReadAsync(TryStartAsync(mohamed, r.Sessions[2]));

        // That another one runs is no reason to refuse it here.
        Assert.Equal([(Wednesday, Wednesday), (NextSunday, Thursday), (Thursday, Thursday)],
            new[] { late, early, onTime }.Select(s => (Text(s, "plannedDate"), Text(s, "heldDate"))));
        Assert.All([late, early, onTime], s => Assert.False(IsNull(s, "runningSince")));
    }

    [Fact]
    public async Task ASupervisorStartsAnySession_WithoutBeingOnTheCareTeam_AndTheHistorySaysWhoItWas()
    {
        using Recording r = await RecordingAsync();

        JsonElement byHuda = await ReadAsync(TryStartAsync(r.Huda, r.Sessions[0]));
        JsonElement byLayla = await ReadAsync(TryStartAsync(r.World.Layla, r.Sessions[1]));

        // Every objective of the IEP is theirs to record.
        Assert.Equal($"{Answers}:-, {Looks}:-, {Says}:-, {Shares}:-", BoardOf(byHuda));
        Assert.Equal(("huda", "layla"), (NameOf(byHuda.GetProperty("recordedBy")), NameOf(byLayla.GetProperty("recordedBy"))));
        Assert.Equal((r.World.MohamedId, false), (Id(byHuda.GetProperty("provider")), Is(byHuda, "isMine")));
        Assert.Equal([("SessionStarted", "layla"), ("SessionStarted", "huda")],
            (await HistoryAsync(r.Huda, r.Iep)).Take(2).Select(h => (Text(h, "kind"), NameOf(h.GetProperty("by")))));

        // Mohamed goes on with it.
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 7))));
    }

    [Fact]
    public async Task WhoReadsTheIep_AndDoesNotGiveTheSession_IsRefused_AndForTheOthersThereIsNone()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(r.World.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient outsider = await StaffAsync(r.World.Ahmed, "outsider", Specialist, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        JsonElement draft = await ReadSessionAsync(r.Mohamed, r.Sessions[1]);
        Func<HttpClient, Task<HttpResponseMessage>>[] requests =
        [
            c => TryStartAsync(c, r.Sessions[0]), c => TryStartAsync(c, draft), c => TryUndoAsync(c, draft), c => TryRecordAsync(c, draft, Record()),
            c => TrySignSessionAsync(c, draft, Record(), finishLater: true), c => TryCompleteSessionAsync(c, draft, Record()),
        ];

        foreach (Func<HttpClient, Task<HttpResponseMessage>> request in requests)
        {
            foreach (HttpClient reader in new[] { r.Rami, sara, coordinator, r.World.Ahmed })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, request(reader));
            }

            foreach (HttpClient stranger in new[] { r.World.Omar, outsider, guardian })
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, request(stranger));
            }
        }

        Assert.Equal((false, false), (Is(await ReadSessionAsync(r.Rami, r.Sessions[0]), "canStart"), Is(await ReadSessionAsync(r.Rami, draft), "canRecord")));
        Assert.Equal(draft.GetRawText(), (await ReadSessionAsync(r.Mohamed, draft)).GetRawText());

        // Who left the care team does not record any more, and finds nothing.
        await RemoveMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryRecordAsync(r.Mohamed, draft, Record()));
        await ReadAsync(TryUndoAsync(r.Huda, draft));
    }

    [Fact]
    public async Task OnlyAPlannedSession_IsStarted_OverTheVersionThatTheCallerKnows()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryStartAsync(r.Mohamed, r.Sessions[0], Version(r.Sessions[0])));
        JsonElement draft = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyStarted, TryStartAsync(r.Mohamed, draft, Version(draft)));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, draft, Record(), finishLater: true));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyStarted, TryStartAsync(r.Huda, draft));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_started", TryRecordAsync(r.Mohamed, r.Sessions[1], Record()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_started", TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_started", TryCompleteSessionAsync(r.Mohamed, r.Sessions[1], Record()));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotDraft, TryUndoAsync(r.Mohamed, r.Sessions[1]));
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, SendVersionedAsync(
            r.Mohamed, HttpMethod.Post, $"/api/v1/iep/sessions/{Guid.CreateVersion7()}/start", null, null));
    }

    [Fact]
    public async Task TwoWhoStartItAtOnce_StartItOnce()
    {
        using Recording r = await RecordingAsync();

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryStartAsync(r.Mohamed, r.Sessions[0], Version(r.Sessions[0])), () => TryStartAsync(r.Huda, r.Sessions[0], Version(r.Sessions[0])));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadyStarted, Task.FromResult(answers[1]));
        Assert.Equal(r.World.MohamedId, Id((await ReadSessionAsync(r.Huda, r.Sessions[0])).GetProperty("recordedBy")));
        Assert.Single(await HistoryAsync(r.Huda, r.Iep), h => Text(h, "kind") == "SessionStarted");
    }

    /// <summary>The session with the last number is the one that a lower total takes.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStart_AndALowerTotalAtOnce_NeverRemoveAStartedSession(bool startFirst)
    {
        using Recording r = await RecordingAsync();
        Func<Task<HttpResponseMessage>> start = () => TryStartAsync(r.Mohamed, r.Sessions[3]);
        Func<Task<HttpResponseMessage>> lower = () => TryTotalAsync(r.Huda, r.Iep, r.Service, 3);

        HttpResponseMessage[] answers = await InTurnAsync(r.World, startFirst ? [start, lower] : [lower, start]);

        await ReadAsync(Task.FromResult(answers[0]));
        if (startFirst)
        {
            await ReadAsync(Task.FromResult(answers[1]));
            Assert.Equal("1 2 4:Draft", await LineOfAsync(r.Huda, r.Iep, r.Service));
        }
        else
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, Task.FromResult(answers[1]));
            Assert.Equal("1 2 3", await LineOfAsync(r.Huda, r.Iep, r.Service));
        }
    }

    [Fact]
    public async Task AStartIsUndone_WhileNothingIsRecorded_AndTheSessionIsPlannedAsBefore()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Wednesday));
        JsonElement planned = await ReadSessionAsync(r.Mohamed, r.Sessions[1]);
        JsonElement draft = await ReadAsync(TryStartAsync(r.Mohamed, planned));

        // A result and each of the notes is something that is recorded.
        foreach (object record in new[]
        {
            Record(Score(Own(r.Iep, Looks), 0)), RecordOf(Today, 45, "SECRET-NOTE", null, Blank(Own(r.Iep, Looks))),
            RecordOf(Today, 45, null, "SECRET-NOTE"),
        })
        {
            Assert.False(Is(await ReadAsync(TryRecordAsync(r.Mohamed, draft, record)), "canUndoStart"));
            await AssertRefusedAsync(HttpStatusCode.Conflict, HasRecord, TryUndoAsync(r.Mohamed, draft));
        }

        // The held date and the minutes do not count.
        draft = await ReadAsync(TryRecordAsync(r.Mohamed, draft, RecordOf(null, 20, " ", null)));
        Assert.True(Is(draft, "canUndoStart"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryUndoAsync(r.Mohamed, draft, Version(planned)));
        JsonElement undone = await ReadAsync(TryUndoAsync(r.Mohamed, draft, Version(draft)));

        Assert.Equal(WithoutVersion(planned), WithoutVersion(undone));
        Assert.Equal($"1 2@{Wednesday} 3 4", await LineOfAsync(r.Huda, r.Iep, r.Service));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("SessionStartUndone", Text(line, "kind"));
        Assert.Equal([("status", "Draft", "Planned")], ChangesOf(line));
        await ReadAsync(TryPlanAsync(r.Huda, undone, Thursday));
        await ReadAsync(TryStartAsync(r.Mohamed, undone));
    }

    [Fact]
    public async Task ASignedSession_IsNotPlannedAgain()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(), finishLater: true));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotDraft, TryUndoAsync(r.Mohamed, r.Sessions[0]));

        await ReadAsync(TryCompleteSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 3))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotDraft, TryUndoAsync(r.Huda, r.Sessions[0]));
    }

    [Fact]
    public async Task AfterAnUndoneStart_ItFollowsItsServiceAgain_AsAPlannedSessionDoes()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Thursday));
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        foreach (JsonElement session in r.Sessions[..3])
        {
            await ReadAsync(TryStartAsync(mohamed, session));
        }

        // The Drafts stay as they are meanwhile.
        await ReadAsync(TryPutAsync(huda, r.Iep, UrlOf(r.Service), Session(Id(r.Service.GetProperty("service")), null, "Individual", 2, 60)));
        await ReadAsync(TryPutAsync(huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));
        Assert.Equal([(45, r.World.MohamedId), (45, r.World.MohamedId), (45, r.World.MohamedId), (60, r.RamiId)], await LengthsAsync());

        foreach (JsonElement session in r.Sessions[..3])
        {
            await ReadAsync(TryUndoAsync(mohamed, session));
        }

        // Mohamed can have held the one of yesterday. That of today and the one without a day go to Rami.
        Assert.Equal([(60, r.World.MohamedId), (60, r.RamiId), (60, r.RamiId), (60, r.RamiId)], await LengthsAsync());
        await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryStartAsync(mohamed, r.Sessions[1]));

        async Task<(int, Guid)[]> LengthsAsync() =>
            [.. (await SessionsOfAsync(huda, r.Iep, r.Service)).Select(s => (Number(s, "minutes") ?? 0, Id(s.GetProperty("provider"))))];
    }

    [Fact]
    public async Task AfterAnUndoneStart_ThereCanBeMoreThanTheTotal_UntilTheNextEdit_WhichAsksForItsDay()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Wednesday), (3, Thursday), (4, NextSunday));
        foreach (JsonElement session in r.Sessions)
        {
            await ReadAsync(TryStartAsync(r.Mohamed, session));
        }

        // Once a week for two weeks are two, and the four that are recorded stay.
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service), Weekly(r)));
        await ReadAsync(TryUndoAsync(r.Mohamed, r.Sessions[2]));
        await ReadAsync(TryUndoAsync(r.Mohamed, r.Sessions[3]));
        string line = $"1@{Wednesday}:Draft 2@{Wednesday}:Draft 3@{Thursday} 4@{NextSunday}";
        Assert.Equal(line, await LineOfAsync(r.Huda, r.Iep, r.Service));
        Assert.Equal(2, Number(await ReadSessionAsync(r.Huda, r.Sessions[3]), "total"));

        // Another provider takes nothing away by itself, and is an edit all the same.
        JsonElement refused = await ReadAsync(
            TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }), HttpStatusCode.Conflict);
        Assert.Equal(RemovesDays, Text(refused, "code"));
        Assert.Equal([Thursday, NextSunday], DaysOf(refused));

        // So is a later end date: with a third week the total is three.
        refused = await ReadAsync(TryPutAsync(r.Huda, r.Iep, "end-date", new { endDate = "2030-01-29" }), HttpStatusCode.Conflict);
        Assert.Equal([NextSunday], DaysOf(refused));
        Assert.Equal(line, await LineOfAsync(r.Huda, r.Iep, r.Service));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "end-date", new { endDate = "2030-01-29", confirmedDays = DaysOf(refused) }));
        Assert.Equal($"1@{Wednesday}:Draft 2@{Wednesday}:Draft 3@{Thursday}", await LineOfAsync(r.Huda, r.Iep, r.Service));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));
    }

    [Fact]
    public async Task AnotherProvider_IsSavedWithTheDaysThatWereConfirmed()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (3, Thursday));
        foreach (JsonElement session in r.Sessions[..3])
        {
            await ReadAsync(TryStartAsync(r.Mohamed, session));
        }

        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service), Weekly(r)));
        await ReadAsync(TryUndoAsync(r.Mohamed, r.Sessions[2]));

        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId, confirmedDays = new[] { Thursday } }));

        Assert.Equal("1:Draft 2:Draft", await LineOfAsync(r.Huda, r.Iep, r.Service));
        Assert.Contains(("sessions", "3", "2"), ChangesOf((await HistoryAsync(r.Huda, r.Iep))[0]));
    }

    [Fact]
    public async Task AnExtraSession_IsOneMore_AlsoWhenThereAreMoreThanTheTotal()
    {
        using Recording r = await RecordingAsync();
        foreach (JsonElement session in r.Sessions[..3])
        {
            await ReadAsync(TryStartAsync(r.Mohamed, session));
        }

        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service), Weekly(r)));
        await ReadAsync(TryUndoAsync(r.Mohamed, r.Sessions[1]));

        JsonElement read = await ReadAsync(TryAddExtraAsync(r.Huda, r.Iep, r.Service));

        Assert.Equal((4, 2), (Number(SessionServices(read)[0], "totalSessions"), Number(SessionServices(read)[0], "extraSessions")));
        Assert.Equal("1:Draft 2 3:Draft 4", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }

    [Fact]
    public async Task AServiceThatEnded_StillHasItsSessionsRecorded_AndGetsNoneBackWhenAStartIsUndone()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryPostAsync(r.Huda, r.Iep, UrlOf(r.Service, "/end"), new { endDate = Today }));
        Assert.Equal("1:Draft 2", await LineOfAsync(r.Huda, r.Iep, r.Service));

        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryUndoAsync(r.Mohamed, r.Sessions[0]));

        Assert.Equal("1 2:Draft", await LineOfAsync(r.Huda, r.Iep, r.Service));
    }

    [Fact]
    public async Task AnIepThatEnded_RefusesEveryStep_AndAReopenedOneGoesOn()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record(), finishLater: true));
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryStartAsync(client, r.Sessions[2]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryUndoAsync(client, r.Sessions[0]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryRecordAsync(client, r.Sessions[0], Record()));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TrySignSessionAsync(client, r.Sessions[0], Record()));
            await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryCompleteSessionAsync(client, r.Sessions[1], Record()));
            JsonElement read = await ReadSessionAsync(client, r.Sessions[0]);
            Assert.Equal((false, false, false), (Is(read, "canRecord"), Is(read, "canUndoStart"), Is(read, "canSign")));
            Assert.False(Is(await ReadSessionAsync(client, r.Sessions[2]), "canStart"));
        }

        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 4))));
        await ReadAsync(TryCompleteSessionAsync(r.Mohamed, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 4))));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[2]));
    }

    /// <summary>The service once a week: two sessions until <see cref="SessionTestBase.End"/>.</summary>
    private static object Weekly(Recording r) =>
        new { serviceId = Id(r.Service.GetProperty("service")), sessionsPerWeek = 1, sessionMinutes = 45, mode = "Individual" };

    private static string WithoutVersion(JsonElement session) =>
        string.Join('\n', session.EnumerateObject().Where(p => p.Name != "version").Select(p => p.ToString()));
}
