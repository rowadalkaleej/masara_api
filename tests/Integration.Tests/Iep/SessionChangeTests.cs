using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: a change of a Complete session: who proposes one, who makes one at once, and what is refused.</summary>
public sealed class SessionChangeTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string Waiting = "iep.session_changes.waiting";
    private const string CompleteOnly = "iep.session_changes.complete_only";
    private const string NothingChanged = "iep.session_changes.nothing_changed";

    [Fact]
    public async Task WhoHoldsTheSession_ProposesAChange_AndTheOldValueCounts_WhileBothAreShown()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);
        Assert.Equal((false, true, false, false), RightsOn(complete));
        Assert.Empty(ChangesIn(complete));

        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(
            r.Mohamed, complete, RecordOf(Today, 30, "نص", null, Score(Own(r.Iep, Looks), 8), Count(Own(r.Iep, Says), 3)), " أخطأت في الرقم. ", Version(complete)));

        // The session says what it said.
        Assert.Equal(("Complete", "5", 45, null), (Text(proposed, "status"), ResultOf(proposed, Looks), Number(proposed, "actualMinutes"), Text(proposed, "sessionNote")));
        Assert.Equal((true, false), (Is(proposed, "hasWaitingChange"), Is(proposed, "canPropose")));
        Assert.NotEqual(Version(complete), Version(proposed));
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.Huda })
        {
            JsonElement change = Assert.Single(ChangesIn(await ReadSessionAsync(reader, complete)));
            Assert.Equal(("Waiting", r.World.MohamedId, "أخطأت في الرقم."), (Text(change, "status"), Id(change.GetProperty("by")), Text(change, "reason")));
            Assert.True(IsNull(change, "decidedBy") && IsNull(change, "decidedAt") && IsNull(change, "rejectReason") && IsNull(change, "rejectCode"));
            Assert.Equal((45, null, $"{Looks}:5"), RecordIn(change, "before"));
            Assert.Equal((30, "نص", $"{Looks}:8 {Says}:3"), RecordIn(change, "after"));
            JsonElement words = change.GetProperty("after").GetProperty("results").EnumerateArray().Single(x => Text(x.GetProperty("performance"), "en") == Says);
            Assert.Equal(("Quantity", "words"), (Text(words, "measurementType"), Text(words.GetProperty("unit"), "en")));
        }

        // The Supervisors decide.
        Assert.Equal((false, false, true, true), RightsOn(await ReadSessionAsync(r.Huda, complete)));
        Assert.Equal((false, false, false, true), RightsOn(await ReadSessionAsync(r.Rami, complete)));
        Assert.Equal(1, Number(Assert.Single(ServicesIn(await WeekAsync(r.Huda, r.Iep))), "held"));

        // The history says that there was one, and nothing of what is in it.
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal(("SessionChangeProposed", r.World.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal("session", Assert.Single(ChangesOf(line)).Field);
        Assert.DoesNotContain("أخطأت", line.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryWeek_NamesTheChangesThatWaitOnTheWholeIep_TheOldestFirst_ToEveryReader()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Wednesday));
        await CompleteAsync(r, 2);
        Assert.Empty(WaitingIn(await WeekAsync(r.Huda, r.Iep)));
        JsonElement second = await ProposeAsync(r, 1);
        JsonElement first = await ProposeAsync(r, 0);

        foreach (HttpClient reader in new[] { r.Huda, r.Mohamed, r.Rami, sara })
        {
            foreach (string? week in new[] { null, NextSunday, "2030-02-03" })
            {
                Assert.Equal([(Id(second), Id(ChangesIn(second)[0]), 2), (Id(first), Id(ChangesIn(first)[0]), 1)],
                    WaitingIn(await WeekAsync(reader, r.Iep, week)).Select(c => (c.GetProperty("sessionId").GetGuid(), c.GetProperty("changeId").GetGuid(), NumberIn(c))));
            }
        }

        JsonElement waiting = WaitingIn(await WeekAsync(r.Huda, r.Iep))[0];
        Assert.Equal(["sessionId", "changeId", "service", "number", "heldDate", "by", "at"], waiting.EnumerateObject().Select(p => p.Name));
        Assert.Equal(("Entry SPEECH", Today, r.World.MohamedId),
            (Text(waiting.GetProperty("service"), "nameEn"), Text(waiting, "heldDate"), Id(waiting.GetProperty("by"))));
        Assert.Equal(ChangesIn(await ReadSessionAsync(r.Huda, second))[0].GetProperty("at").GetRawText(), waiting.GetProperty("at").GetRawText());

        // One that is decided goes from it, and the end of the IEP leaves none.
        await ReadAsync(TryAcceptAsync(r.Huda, second, ChangesIn(second)[0]));
        Assert.Equal([1], WaitingIn(await WeekAsync(r.Huda, r.Iep)).Select(NumberIn));
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.Empty(WaitingIn(await WeekAsync(r.Huda, r.Iep)));

        static JsonElement[] WaitingIn(JsonElement week) => [.. week.GetProperty("waitingChanges").EnumerateArray()];
    }

    [Fact]
    public async Task ASupervisorsChange_CountsAtOnce_AndIsKeptInTheSameWay()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await ReadSessionAsync(r.Huda, await CompleteAsync(r, 0));
        Assert.Equal((true, false, false, false), RightsOn(complete));

        JsonElement changed = await ReadAsync(TryChangeSessionAsync(r.Huda, complete, Record(Score(Own(r.Iep, Looks), 9), Score(Own(r.Iep, Shares), 2))));

        changed = await ReadSessionAsync(r.Huda, changed);
        Assert.Equal(("Complete", "9", "2"), (Text(changed, "status"), ResultOf(changed, Looks), ResultOf(changed, Shares)));
        Assert.Equal((r.World.MohamedId, complete.GetProperty("signedAt").GetRawText(), "huda"),
            (Id(changed.GetProperty("signedBy")), changed.GetProperty("signedAt").GetRawText(), NameOf(changed.GetProperty("recordedBy"))));
        JsonElement change = Assert.Single(ChangesIn(changed));
        Assert.Equal(("Applied", "huda", true), (Text(change, "status"), NameOf(change.GetProperty("by")), IsNull(change, "decidedBy")));
        Assert.Equal((45, null, $"{Looks}:5"), RecordIn(change, "before"));
        Assert.Equal((45, null, $"{Looks}:9 {Shares}:2"), RecordIn(change, "after"));
        Assert.Equal("SessionChangeApplied", Text((await HistoryAsync(r.Huda, r.Iep))[0], "kind"));

        // Nothing waits, and nobody is told. The next change stands before it in the list.
        Assert.Equal(0, await RaisedAsync("SessionChangeProposed"));
        changed = await ReadAsync(TryChangeSessionAsync(r.World.Layla, complete, Record(Blank(Own(r.Iep, Shares)))));
        Assert.Equal([("layla", $"{Looks}:9"), ("huda", $"{Looks}:9 {Shares}:2")],
            ChangesIn(changed).Select(c => (NameOf(c.GetProperty("by")), RecordIn(c, "after").Results)));
    }

    /// <summary>A Supervisor who gives a session needs nobody else to decide.</summary>
    [Fact]
    public async Task ASupervisorWhoHoldsTheSession_ChangesItAtOnceToo()
    {
        using Recording r = await RecordingAsync();
        await CompleteAsync(r, 0);
        await Factory.ExecuteAsync(
            "update iep.iep_sessions set \"ProviderId\" = @huda where \"Number\" = 1", ("huda", await Factory.UserIdAsync("huda@masara.test")));

        JsonElement read = await ReadSessionAsync(r.Huda, r.Sessions[0]);
        Assert.Equal((true, true, false), (Is(read, "isMine"), Is(read, "canChange"), Is(read, "canPropose")));
        Assert.Equal("Applied", Text(Assert.Single(ChangesIn(await ReadAsync(
            TryChangeSessionAsync(r.Huda, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 9)))))), "status"));
    }

    [Fact]
    public async Task WithoutAReason_OrWithSomethingMissing_OrWithoutAChange_ItIsRefused_WhoeverSendsIt()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);
        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            foreach (string? reason in new[] { null, "", "  ", new string('س', 2001) })
            {
                await AssertInvalidAsync(TryChangeSessionAsync(client, complete, Record(Score(Own(r.Iep, Looks), 8)), reason), "reason");
            }

            await AssertRefusedAsync(HttpStatusCode.BadRequest, NothingChanged, TryChangeSessionAsync(client, complete, Record(Score(Own(r.Iep, Looks), 5))));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, NothingChanged, TryChangeSessionAsync(client, complete, Record()));
            foreach ((object record, string missing) in new[]
            {
                (Record(Blank(Own(r.Iep, Looks))), "Result"), (RecordOf(null, 45, null, null), "HeldDate"), (RecordOf(Today, null, null, null), "ActualMinutes"),
            })
            {
                JsonElement refused = await ReadAsync(TryChangeSessionAsync(client, complete, record), HttpStatusCode.Conflict);
                Assert.Equal((MissingCode, missing), (Text(refused, "code"), Assert.Single(MissingIn(refused))));
            }

            // By the checks of recording.
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.held_in_future", TryChangeSessionAsync(client, complete, RecordOf(Wednesday, 45, null, null)));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.held_before_start",
                TryChangeSessionAsync(client, complete, RecordOf("2030-01-14", 45, null, null)));
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.session_results.wrong_measure",
                TryChangeSessionAsync(client, complete, Record(Count(Own(r.Iep, Looks), 5))));
            await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryChangeSessionAsync(client, complete, RecordOf(Today, 30, null, null), version: Version(complete) + 1));
        }

        // Whose objectives, too.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.session_results.not_yours", TryChangeSessionAsync(r.Mohamed, complete, Record(Score(Own(r.Iep, Shares), 5))));
        JsonElement read = await ReadSessionAsync(r.Huda, complete);
        Assert.Equal((Version(complete), 0), (Version(read), ChangesIn(read).Length));
    }

    [Theory]
    [InlineData("Planned")]
    [InlineData("Draft")]
    [InlineData("Incomplete")]
    [InlineData("NotHeld")]
    public async Task OnlyACompleteSession_IsChangedWithAReason(string status)
    {
        using Recording r = await RecordingAsync();
        await SetSessionStatusAsync(r.Service, 1, status);

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, CompleteOnly, TryChangeSessionAsync(client, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 8))));
            Assert.Equal((false, false, false, false), RightsOn(await ReadSessionAsync(client, r.Sessions[0])));
        }
    }

    [Fact]
    public async Task NobodyProposesAChange_OfASessionOfAColleague()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement complete = await CompleteAsync(r, 0);

        foreach (HttpClient reader in new[] { r.Rami, sara, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, SessionNotYours, TryChangeSessionAsync(reader, complete, RecordOf(Today, 30, null, null)));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryChangeSessionAsync(r.World.Omar, complete, RecordOf(Today, 30, null, null)));
    }

    [Fact]
    public async Task WhileOneWaits_EveryOtherIsRefused_ASupervisorsOwnToo()
    {
        using Recording r = await RecordingAsync();
        JsonElement session = await ProposeAsync(r, 0);

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda, r.World.Layla })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, Waiting, TryChangeSessionAsync(client, session, RecordOf(Today, 30, null, null)));
        }

        Assert.Single(ChangesIn(await ReadSessionAsync(r.Huda, session)));

        // It is about this session alone.
        await ReadAsync(TryChangeSessionAsync(r.Huda, await CompleteAsync(r, 1), RecordOf(Today, 30, null, null)));
    }

    [Fact]
    public async Task TheBoardOfACompleteSession_HasWhatTheCallerCanSendInAChange_AndForTheOthersWhatWasWorkedOn()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement complete = await CompleteAsync(r, 0);

        Assert.Equal($"{Answers}:-, {Looks}:5, {Says}:-", await BoardAsync(r.Mohamed));
        Assert.Equal($"{Answers}:-, {Looks}:5, {Says}:-, {Shares}:-", await BoardAsync(r.Huda));
        Assert.Equal($"{Looks}:5!", await BoardAsync(r.Rami));
        Assert.Equal($"{Looks}:5!", await BoardAsync(sara));
        Assert.False(Is(await ReadSessionAsync(r.Huda, complete), "canRecord"));

        // The result that is there is put right, and a new one on the same kind of objective is not added.
        await MasterAsync(Own(r.Iep, Looks));
        await MasterAsync(Own(r.Iep, Answers));
        await Factory.ExecuteAsync("update iep.iep_objectives set \"ResponsibleId\" = null where \"Id\" = @id", ("id", Id(Own(r.Iep, Shares))));
        Assert.Equal($"{Answers}:-!, {Looks}:5, {Says}:-", await BoardAsync(r.Mohamed));
        JsonElement read = await ReadSessionAsync(r.Huda, complete);
        Assert.Equal($"{Answers}:-!, {Looks}:5, {Says}:-, {Shares}:-!", BoardOf(read));
        Assert.Equal(("Mastered", null, "NoResponsible"), (Text(Card(read, Answers), "notRecordedBecause"), Text(Card(read, Looks), "notRecordedBecause"),
            Text(Card(read, Shares), "notRecordedBecause")));

        // What the board offers is taken: a forgotten objective and the correction. While that waits nobody sends another one.
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, complete, Record(Score(Own(r.Iep, Looks), 6), Count(Own(r.Iep, Says), 2))));
        Assert.Equal($"{Looks}:5!", BoardOf(proposed));
        Assert.Equal($"{Looks}:5!", await BoardAsync(r.Huda));
        await ReadAsync(TryAcceptAsync(r.Huda, complete, ChangesIn(proposed)[0]));
        Assert.Equal($"{Answers}:-!, {Looks}:6, {Says}:2", await BoardAsync(r.Mohamed));

        // Once the IEP ended there is nothing to change.
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.Equal($"{Looks}:6!, {Says}:2!", await BoardAsync(r.Huda));

        async Task<string> BoardAsync(HttpClient client) => BoardOf(await ReadSessionAsync(client, complete));
    }

    [Fact]
    public async Task TwoProposalsAtOnce_LeaveOneThatWaits_AndTheDatabaseKeepsItSo()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryChangeSessionAsync(r.Mohamed, complete, RecordOf(Today, 30, null, null)),
            () => TryChangeSessionAsync(r.Mohamed, complete, RecordOf(Today, 20, null, null)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Waiting, Task.FromResult(answers[1]));
        Assert.Equal(30, RecordIn(Assert.Single(ChangesIn(await ReadSessionAsync(r.Huda, complete))), "after").Minutes);
        foreach ((string constraint, string sql) in new[]
        {
            ("ux_iep_session_changes_one_waiting",
                "insert into iep.iep_session_changes select r.* from iep.iep_session_changes c, jsonb_populate_record(c, jsonb_build_object('Id', gen_random_uuid()::text)) r"),
            ("ck_iep_session_changes_decided", "update iep.iep_session_changes set \"Status\" = 'Accepted'"),
            ("ck_iep_session_changes_decided", "update iep.iep_session_changes set \"DecidedBy\" = \"MadeBy\", \"DecidedAt\" = now()"),
            ("ck_iep_session_changes_decided", "update iep.iep_session_changes set (\"Status\", \"DecidedBy\", \"DecidedAt\") = ('Rejected', \"MadeBy\", now())"),
            ("ck_iep_session_changes_decided", "update iep.iep_session_changes set (\"Status\", \"RejectReason\", \"DecidedAt\") = ('Rejected', 'x', now())"),
        })
        {
            PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(sql));
            Assert.Equal((constraint, sql), (refused.ConstraintName, sql));
        }
    }

    [Theory]
    [InlineData("Stopped", "iep.session_results.stopped")]
    [InlineData("Mastered", "iep.session_results.mastered")]
    public async Task AResultOfAnObjectiveThatIsNoLongerWorkedOn_IsPutRightOrCleared_ButNoNewOneIsAdded(string status, string code)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement complete = await ReadAsync(TrySignSessionAsync(
            r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5), Count(Own(r.Iep, Says), 3))));
        JsonElement other = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        other = await ReadAsync(TrySignSessionAsync(r.Mohamed, other, Record(Count(Own(r.Iep, Says), 3))));
        await (status == "Stopped" ? ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Looks))) : MasterAsync(Own(r.Iep, Looks)));

        JsonElement corrected = await ReadAsync(TryChangeSessionAsync(r.Huda, complete, Record(Score(Own(r.Iep, Looks), 6))));
        Assert.Equal("6", ResultOf(corrected, Looks));
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, complete, Record(Blank(Own(r.Iep, Looks)))));
        JsonElement cleared = await ReadAsync(TryAcceptAsync(r.Huda, complete, ChangesIn(proposed)[0]));
        Assert.Equal($"{Answers}:-, {Looks}:-!, {Says}:3, {Shares}:-", BoardOf(cleared));

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, code, TryChangeSessionAsync(client, other, Record(Score(Own(r.Iep, Looks), 6))));
        }
    }

    [Fact]
    public async Task AResultOfAnObjectiveThatNobodyIsResponsibleFor_IsPutRightByASupervisor_ButNoNewOneIsAdded()
    {
        using Recording r = await RecordingAsync();
        JsonElement proposed = await ProposeAsync(r, 0);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        JsonElement other = await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[1], Record(Count(Own(r.Iep, Says), 3))));
        other = await ReadAsync(TryChangeSessionAsync(r.Mohamed, other, Record(Score(Own(r.Iep, Looks), 6))));

        // No route takes the responsible person away.
        await Factory.ExecuteAsync("update iep.iep_objectives set \"ResponsibleId\" = null where \"Id\" = @id", ("id", Id(Own(r.Iep, Looks))));

        JsonElement accepted = await ReadAsync(TryAcceptAsync(r.Huda, proposed, ChangesIn(proposed)[0]));
        Assert.Equal("8", ResultOf(accepted, Looks));
        Assert.Equal("7", ResultOf(await ReadAsync(TryChangeSessionAsync(r.Huda, proposed, Record(Score(Own(r.Iep, Looks), 7)))), Looks));
        JsonElement cleared = await ReadAsync(TryChangeSessionAsync(
            r.Huda, proposed, Record(Blank(Own(r.Iep, Looks)), Count(Own(r.Iep, Says), 1))));
        Assert.Equal($"{Answers}:-, {Looks}:-!, {Says}:1, {Shares}:-", BoardOf(cleared));

        // A new one is refused, when it is accepted and when a Supervisor adds it.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_results.no_responsible", TryAcceptAsync(r.Huda, other, ChangesIn(other)[0]));
        await ReadAsync(TryRejectAsync(r.Huda, other, ChangesIn(other)[0]));
        await AssertRefusedAsync(
            HttpStatusCode.Conflict, "iep.session_results.no_responsible", TryChangeSessionAsync(r.Huda, other, Record(Score(Own(r.Iep, Looks), 6))));
    }

    [Fact]
    public async Task TheMeasureOfAnObjective_Stays_WhileAChangeWithAResultOfItWaits()
    {
        using Recording r = await RecordingAsync();
        JsonElement complete = await CompleteAsync(r, 0);
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Mohamed, complete, Record(Percent(Own(r.Iep, Answers), 1, 2))));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.objectives.measure_in_use", TryMeasureAsync());
        await ReadAsync(TryRejectAsync(r.Huda, complete, ChangesIn(proposed)[0]));
        await ReadAsync(TryMeasureAsync());

        // What was proposed still reads as it was meant.
        JsonElement result = ChangesIn(await ReadSessionAsync(r.Rami, complete))[0].GetProperty("after").GetProperty("results").EnumerateArray()
            .Single(x => Text(x.GetProperty("performance"), "en") == Answers);
        Assert.Equal(("PercentCorrect", 50m), (Text(result, "measurementType"), NumberOf(result.GetProperty("result"), "percentage")));

        Task<HttpResponseMessage> TryMeasureAsync() => TryEditObjectiveAsync(
            r.Huda, r.Iep, Own(r.Iep, Answers), v => (v["measurementType"], v["target"], v["trials"], v["minimumAttempts"]) = ("Rating", 8, null, null));
    }

    /// <summary>canChange, canPropose, canDecide, and that one waits.</summary>
    private static (bool Change, bool Propose, bool Decide, bool Waits) RightsOn(JsonElement session) =>
        (Is(session, "canChange"), Is(session, "canPropose"), Is(session, "canDecide"), Is(session, "hasWaitingChange"));

    /// <summary>The minutes, the session note and the results by performance.</summary>
    private static (int? Minutes, string? Note, string Results) RecordIn(JsonElement change, string which)
    {
        JsonElement record = change.GetProperty(which);
        return (Number(record, "actualMinutes"), Text(record, "sessionNote"), string.Join(' ', record.GetProperty("results").EnumerateArray()
            .Select(x => $"{Text(x.GetProperty("performance"), "en")}:{Number(x.GetProperty("result"), "score") ?? NumberOf(x.GetProperty("result"), "quantity")}")
            .Order(StringComparer.Ordinal)));
    }
}
