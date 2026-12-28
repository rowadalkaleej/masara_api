using System.Net;
using System.Text.Json;
using BuildingBlocks.Jobs;
using BuildingBlocks.Persistence;
using Integration.Tests.Diagnosis;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 95: what keeps a session from starting, one that already took place, and one that is left open too long. Salem has his sessions
/// with Mohamed, and so has another student.</summary>
public sealed class RunningSessionTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    private const string StudentBusy = "iep.sessions.student_busy";
    private const string TeacherBusy = "iep.sessions.teacher_busy";
    private const string RoomBusy = "iep.sessions.room_busy";
    private const string LeftOpenJob = "iep.sessions-left-open";
    private const string LeftOpenKey = "iep.session_left_open";
    private const string RunningSessionId = "runningSessionId";

    // ---- the checks

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileTheStudentIsInARunningSession_NoOtherOfTheirsStarts_UntilItIsSaved_SignedOrNot(bool isSigned)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[1], r.RamiId));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        // Rami reads the IEP, and not that this Draft runs.
        JsonElement refused = await ReadAsync(TryStartAsync(r.Rami, r.Sessions[1]), HttpStatusCode.Conflict);
        Assert.Equal(StudentBusy, Text(refused, "code"));
        Assert.False(refused.TryGetProperty(RunningSessionId, out _));
        Assert.DoesNotContain(Id(r.Sessions[0]).ToString(), refused.GetRawText(), StringComparison.Ordinal);
        refused = await ReadAsync(TryStartAsync(r.Huda, r.Sessions[1]), HttpStatusCode.Conflict);
        Assert.Equal((StudentBusy, Id(r.Sessions[0])), (Text(refused, "code"), refused.GetProperty(RunningSessionId).GetGuid()));

        // What the page saves by itself does not end it.
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(), keepRunning: true));
        await AssertRefusedAsync(HttpStatusCode.Conflict, StudentBusy, TryStartAsync(r.Rami, r.Sessions[1]));
        Assert.Equal("Planned", Text(await ReadSessionAsync(r.Rami, r.Sessions[1]), "status"));

        await ReadAsync(isSigned
            ? TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(), finishLater: true)
            : TryRecordAsync(r.Mohamed, r.Sessions[0], Record()));

        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[1]));
    }

    [Fact]
    public async Task WhileWhoHoldsItIsInARunningSession_WithAnyStudent_ItDoesNotStart_AlsoForASupervisor()
    {
        using Recording r = await RecordingAsync();
        JsonElement[] others = await OthersAsync(r);

        // Rami holds this one of Mohamed's, so it is not Mohamed who is busy.
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[0]));
        await ReadAsync(TryStartAsync(r.Mohamed, others[0]));
        await ReadAsync(TryRecordAsync(r.Rami, r.Sessions[0], Record()));

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            JsonElement refused = await ReadAsync(TryStartAsync(client, r.Sessions[1]), HttpStatusCode.Conflict);
            Assert.Equal((TeacherBusy, Id(others[0])), (Text(refused, "code"), refused.GetProperty(RunningSessionId).GetGuid()));
        }

        await ReadAsync(TryRecordAsync(r.Mohamed, others[0], Record()));
        await ReadAsync(TryStartAsync(r.Huda, r.Sessions[1]));
    }

    [Fact]
    public async Task WhileTheRoomIsInUse_ItDoesNotStart_AndOneWithoutARoomDoes()
    {
        using Recording r = await RecordingAsync();
        (JsonElement[] others, Guid blue) = await BothInOneRoomAsync(r);
        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[0]));

        // The Room is named, and neither the student nor the session that is in it.
        JsonElement refused = await ReadAsync(TryStartAsync(r.Mohamed, others[0]), HttpStatusCode.Conflict);
        Assert.Equal((RoomBusy, blue, "Blue"), (Text(refused, "code"), refused.GetProperty("roomId").GetGuid(), Text(refused, "roomName")));
        Assert.All([Id(r.Sessions[0]).ToString(), r.World.Student.ToString(), "سالم"],
            hidden => Assert.DoesNotContain(hidden, refused.GetRawText(), StringComparison.Ordinal));
        Assert.False(refused.TryGetProperty(RunningSessionId, out _));

        await ReadAsync(TryStartAsync(r.Mohamed, others[1]));
        await ReadAsync(TryRecordAsync(r.Mohamed, others[1], Record()));
        await ReadAsync(TryRecordAsync(r.Rami, r.Sessions[0], Record()));
        await ReadAsync(TryStartAsync(r.Mohamed, others[0]));
    }

    [Fact]
    public async Task OfTwoStartsAtOnce_ForOneTeacher_OneIsRefused()
    {
        using Recording r = await RecordingAsync();
        JsonElement[] others = await OthersAsync(r);

        HttpResponseMessage[] answers = await InTurnForAsync(
            "iep.running_teacher", r.World.MohamedId, () => TryStartAsync(r.Mohamed, r.Sessions[0]), () => TryStartAsync(r.Huda, others[0]));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, TeacherBusy, Task.FromResult(answers[1]));
        Assert.Equal("Planned", Text(await ReadSessionAsync(r.Huda, others[0]), "status"));
    }

    [Fact]
    public async Task OfTwoStartsAtOnce_InOneRoom_OneIsRefused()
    {
        using Recording r = await RecordingAsync();
        (JsonElement[] others, Guid blue) = await BothInOneRoomAsync(r);

        HttpResponseMessage[] answers = await InTurnForAsync(
            "iep.running_room", blue, () => TryStartAsync(r.Mohamed, others[0]), () => TryStartAsync(r.Rami, r.Sessions[0]));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, RoomBusy, Task.FromResult(answers[1]));
        Assert.Equal("Planned", Text(await ReadSessionAsync(r.Huda, r.Sessions[0]), "status"));
    }

    /// <summary>Whatever writes it.</summary>
    [Fact]
    public async Task TheDatabase_KeepsAPersonAndARoomInOneRunningSession()
    {
        using Recording r = await RecordingAsync();
        (JsonElement[] _, Guid blue) = await BothInOneRoomAsync(r);
        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[0]));

        await AssertKeptAsync("ex_iep_sessions_running_teacher", r.RamiId, null);
        await AssertKeptAsync("ex_iep_sessions_running_room", r.World.MohamedId, blue);

        async Task AssertKeptAsync(string constraint, Guid provider, Guid? room)
        {
            PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
                """
                update iep.iep_sessions s set "Status" = 'Draft', "RecordedBy" = s."ProviderId", "ProviderId" = @provider, "PlannedDate" = date '2030-01-15',
                    "RoomId" = @room, "RunningSince" = o."RunningSince" + interval '89 minutes'
                from iep.iep_sessions o where o."Id" = @running and s."Id" = @other
                """,
                ("provider", provider), ("room", (object?)room ?? DBNull.Value), ("running", Id(r.Sessions[0])), ("other", Id(r.Sessions[1]))));
            Assert.Equal(constraint, refused.ConstraintName);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStart_ThatAWriterWithoutTheLocksOvertakes_IsRefusedWithTheReason(bool isRoom)
    {
        using Recording r = await RecordingAsync();
        (JsonElement[] others, _) = await BothInOneRoomAsync(r);

        // Mohamed's session with another student runs in the Room Blue. Rami starts one in that Room, or Mohamed one without a Room.
        (HttpClient client, JsonElement session) = isRoom ? (r.Rami, r.Sessions[0]) : (r.Mohamed, r.Sessions[1]);
        Task<HttpResponseMessage> answer = Factory.SendWhileAnotherCommitsAsync(
            "update iep.iep_sessions set \"Status\" = 'Draft', \"RecordedBy\" = \"ProviderId\", \"RunningSince\" = @now where \"Id\" = @running",
            [("now", Factory.Clock.GetUtcNow()), ("running", Id(others[0]))], () => TryStartAsync(client, session));

        await AssertRefusedAsync(HttpStatusCode.Conflict, isRoom ? RoomBusy : TeacherBusy, answer);
        Assert.Equal("Planned", Text(await ReadSessionAsync(r.Huda, session), "status"));
    }

    // ---- one that already took place

    [Fact]
    public async Task OneThatAlreadyTookPlace_IsADraftOfItsPlannedDate_ThatDoesNotRun_WhateverElseRuns()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, NextSunday), (3, Thursday));
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[2]));
        Assert.Equal((true, true), (Is(await ReadSessionAsync(mohamed, r.Sessions[0]), "canEnterAsHeld"), Is(await ReadSessionAsync(mohamed, r.Sessions[3]), "canEnterAsHeld")));

        JsonElement late = await ReadAsync(TryEnterAsHeldAsync(mohamed, r.Sessions[0]));
        JsonElement withoutDay = await ReadAsync(TryEnterAsHeldAsync(mohamed, r.Sessions[3]));

        Assert.Equal([("Draft", Wednesday, Wednesday, 45), ("Draft", null, Thursday, 45)],
            new[] { late, withoutDay }.Select(s => (Text(s, "status"), Text(s, "plannedDate"), Text(s, "heldDate"), Number(s, "actualMinutes") ?? 0)));
        Assert.All([late, withoutDay], s => Assert.True(IsNull(s, "runningSince") && !Is(s, "isLeftOpenTooLong") && Is(s, "canUndoStart") && Is(s, "canSign")));

        // One of a later day was not held yet. It can be started.
        Assert.Equal((true, false), (Is(await ReadSessionAsync(mohamed, r.Sessions[1]), "canStart"), Is(await ReadSessionAsync(mohamed, r.Sessions[1]), "canEnterAsHeld")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.day_to_come", TryEnterAsHeldAsync(mohamed, r.Sessions[1]));

        // It is in nobody's way.
        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[2], Record()));
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.already_started", TryEnterAsHeldAsync(mohamed, late));
    }

    // ---- left open too long

    [Fact]
    public async Task AfterTwiceItsLength_ItIsInNobodysWay_AndIsStillSaved_WithoutRunningAgain()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 7)), keepRunning: true));
        Factory.Clock.Advance(TimeSpan.FromMinutes(88));
        using (HttpClient before = await MohamedAsync())
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, StudentBusy, TryStartAsync(before, r.Sessions[1]));
            Assert.False(Is(await ReadSessionAsync(before, r.Sessions[0]), "isLeftOpenTooLong"));
        }

        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient rami = await LaterAsync("rami");
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));

        // Who may record it sees the warning, on the session and in the list. For the others it says nothing.
        Assert.All([await ReadSessionAsync(mohamed, r.Sessions[0]), await ReadSessionAsync(huda, r.Sessions[0])],
            s => Assert.Equal((true, false, "7"), (Is(s, "isLeftOpenTooLong"), IsNull(s, "runningSince"), ResultOf(s, Looks))));
        Assert.False(Is(await ReadSessionAsync(rami, r.Sessions[0]), "isLeftOpenTooLong"));
        Assert.Equal([(1, true), (2, false)], (await ItemsAsync(mohamed, NeedingAction)).Select(i => (NumberIn(i.GetProperty("session")), Is(i, "isLeftOpenTooLong"))).Order());

        JsonElement saved = await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 8)), keepRunning: true));
        Assert.Equal((true, "8"), (Is(saved, "isLeftOpenTooLong"), ResultOf(saved, Looks)));
        Assert.False(Is(await ReadSessionAsync(mohamed, r.Sessions[1]), "isLeftOpenTooLong"));
        JsonElement signed = await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], Record()));
        Assert.Equal(("Complete", false), (Text(signed, "status"), Is(signed, "isLeftOpenTooLong")));
    }

    [Theory]
    [InlineData("later")]
    [InlineData("sign")]
    [InlineData("undo")]
    [InlineData("end")]
    public async Task WhoHoldsItAndTheSupervisorsAreToldOnce_AndItIsHandledOnceItIsClosed(string how)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await RunJobAsync(LeftOpenJob);
        Assert.Empty(await ToldAsync(r.Mohamed, LeftOpenKey));
        Factory.Clock.Advance(TimeSpan.FromMinutes(90));
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient rami = await LaterAsync("rami");
        uint version = Version(await ReadSessionAsync(mohamed, r.Sessions[0]));

        await RunJobAsync(LeftOpenJob);
        await RunJobAsync(LeftOpenJob);

        foreach (HttpClient told in new[] { mohamed, huda })
        {
            JsonElement message = Assert.Single(await ToldAsync(told, LeftOpenKey));
            Assert.Equal($"/iep/sessions/{Id(r.Sessions[0])}", Text(message, "link"));
            Assert.Contains("سالم", Text(message, "bodyAr"), StringComparison.Ordinal);
            Assert.DoesNotContain("{", Text(message, "bodyAr") + Text(message, "bodyEn"), StringComparison.Ordinal);
            await AssertWaitingAsync(told, LeftOpenKey, waiting: 1, handled: 0);
        }

        Assert.Empty(await ToldAsync(rami, LeftOpenKey));

        // The page of the teacher saves over the version that it knows.
        Assert.Equal(version, Version(await ReadSessionAsync(mohamed, r.Sessions[0])));
        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], Record(), keepRunning: true, version));
        await DrainOutboxAsync();
        await AssertWaitingAsync(huda, LeftOpenKey, waiting: 1, handled: 0);

        await ReadAsync(how switch
        {
            "later" => TryRecordAsync(mohamed, r.Sessions[0], Record()),
            "sign" => TrySignSessionAsync(mohamed, r.Sessions[0], Record(), finishLater: true),
            "undo" => TryUndoAsync(mohamed, r.Sessions[0]),
            _ => TryCancelIepAsync(huda, r.Iep),
        });
        await DrainOutboxAsync();
        await AssertWaitingAsync(mohamed, LeftOpenKey, waiting: 0, handled: 1);
        await AssertWaitingAsync(huda, LeftOpenKey, waiting: 0, handled: 1);
        if (how != "undo")
        {
            return;
        }

        // Another run of it is told again.
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        Factory.Clock.Advance(TimeSpan.FromMinutes(90));
        await RunJobAsync(LeftOpenJob);
        using HttpClient later = await MohamedAsync();
        await AssertWaitingAsync(later, LeftOpenKey, waiting: 1, handled: 1);
    }

    [Fact]
    public async Task OneThatWasSavedBeforeTheMessageGoesOut_IsNotTold()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await DrainOutboxAsync();
        Factory.Clock.Advance(TimeSpan.FromMinutes(90));
        using HttpClient mohamed = await MohamedAsync();
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == LeftOpenJob).RunAsync(CancellationToken.None);
        }

        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], Record()));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(mohamed, LeftOpenKey));
    }

    // ---- the world

    /// <summary>The sessions of another student with Mohamed.</summary>
    private async Task<JsonElement[]> OthersAsync(Recording r)
    {
        (_, Guid iep, _) = await CopyForAnotherStudentAsync(r.World, r.Iep, "1800000002");
        JsonElement other = await GetAsync(r.Huda, IepUrl(iep));
        return await SessionsOfAsync(r.Huda, other, Assert.Single(SessionServices(other)));
    }

    /// <summary>The first session of Salem, which Rami holds, and the first of another student with Mohamed are today in the Room Blue.</summary>
    private async Task<(JsonElement[] Others, Guid Blue)> BothInOneRoomAsync(Recording r)
    {
        JsonElement[] others = await OthersAsync(r);
        Guid blue = await RoomAsync(r.Huda, "Blue");
        await PlaceAsync(r.Huda, Id(r.Service), Today, blue);
        await PlaceAsync(r.Huda, others[0].GetProperty("sessionServiceId").GetGuid(), Today, blue);
        await ApproveWeekAsync(r.Huda, Today);
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));
        return (others, blue);
    }

    /// <summary>Answers each once those before it wait for this lock, so they get it in this order.</summary>
    private Task<HttpResponseMessage[]> InTurnForAsync(string purpose, Guid id, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync("select pg_advisory_xact_lock(@key)", [("key", AdvisoryLocks.Key(purpose, id))], requests);
}
