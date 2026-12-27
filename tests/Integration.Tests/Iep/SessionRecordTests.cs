using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 89: what is recorded in a session: the results, the held date, the minutes and the notes, and who may record which
/// objective.</summary>
public sealed class SessionRecordTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string WrongMeasure = "iep.session_results.wrong_measure";
    private const string HelpOnRating = "iep.session_results.help_on_rating";
    private const string MeasureInUse = "iep.objectives.measure_in_use";

    [Fact]
    public async Task EachMeasurementType_HasAResultOfItsOwn_AndHelpGivenIsOptional()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        JsonElement saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf(
            Today, 40, " بدأ متأخرا ", "أرهقه الصباح",
            Score(Own(r.Iep, Looks), 7, " نظر إلى المعلم "), Count(Own(r.Iep, Says), 3.5m, "Verbal"), Percent(Own(r.Iep, Answers), 2, 3))));

        Assert.Equal($"{Answers}:2/3, {Looks}:7, {Says}:3.5", BoardOf(saved));
        Assert.Equal(("بدأ متأخرا", "أرهقه الصباح", 40, 45),
            (Text(saved, "sessionNote"), Text(saved, "internalNote"), Number(saved, "actualMinutes"), Number(saved, "minutes")));
        JsonElement looks = Card(saved, Looks).GetProperty("result");
        Assert.Equal(("نظر إلى المعلم", null), (Text(looks, "note"), Text(looks, "helpGiven")));
        Assert.Equal("Verbal", Text(Card(saved, Says).GetProperty("result"), "helpGiven"));
        JsonElement answers = Card(saved, Answers).GetProperty("result");
        Assert.Equal((66.67m, null), (NumberOf(answers, "percentage"), Text(answers, "helpGiven")));
        Assert.Empty(MissingIn(saved));
        Assert.Equal("Draft", Text(saved, "status"));

        // The next one replaces what it names, and 0 is a result. The date, the minutes and the notes are always sent.
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf(null, null, null, null, Score(Own(r.Iep, Looks), 0))));
        Assert.Equal($"{Answers}:2/3, {Looks}:0, {Says}:3.5", BoardOf(saved));
        Assert.True(IsNull(saved, "sessionNote") && IsNull(saved, "internalNote") && IsNull(Card(saved, Looks).GetProperty("result"), "note"));
        Assert.Equal(["HeldDate", "ActualMinutes"], MissingIn(saved));
    }

    [Fact]
    public async Task AResultThatIsLeftOut_StaysAsItIs_AndOnlyABlankOneClearsIt()
    {
        using Recording r = await RecordingAsync();
        JsonElement started = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        // Blank for an objective without a result, also one that he does not record: nothing changes.
        JsonElement saved = await ReadAsync(TryRecordAsync(
            r.Mohamed, r.Sessions[0], Record(Blank(Own(r.Iep, Looks)), Blank(Own(r.Iep, Shares))), keepRunning: true));
        Assert.Equal((Version(started), $"{Answers}:-, {Looks}:-, {Says}:-"), (Version(saved), BoardOf(saved)));

        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 7), Count(Own(r.Iep, Says), 2))));
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record()));
        Assert.Equal($"{Answers}:-, {Looks}:7, {Says}:2", BoardOf(saved));
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Blank(Own(r.Iep, Looks)))));
        Assert.Equal($"{Answers}:-, {Looks}:-, {Says}:2", BoardOf(saved));

        // A note of nothing but spaces is none.
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(new { objectiveId = Id(Own(r.Iep, Says)), note = "  " })));
        Assert.Equal(["Result"], MissingIn(saved));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.iep_session_results"));
    }

    /// <summary>The version of the session does not move when somebody else becomes responsible, so it cannot refuse his page.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AResultOfAnObjectiveThatBecameTheirsMeanwhile_IsNotWipedByAPageThatNeverSentIt(bool withAnotherProvider)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], Record(Score(Own(r.Iep, Shares), 4, "مع زميل")), keepRunning: true));
        JsonElement page = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.False(Is(Card(page, Shares), "canRecord"));

        await ReadAsync(withAnotherProvider
            ? TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new
            {
                providerId = r.RamiId, takenOver = new[] { new { objectiveId = Id(Own(r.Iep, Shares)), responsibleId = r.World.MohamedId } },
            })
            : TryGiveToAsync(r.Huda, r.Iep, Own(r.Iep, Shares), r.World.MohamedId));
        JsonElement saved = await ReadAsync(
            TryRecordAsync(r.Mohamed, page, Record(Score(Own(r.Iep, Looks), 3)), keepRunning: true, Version(page)));

        Assert.Equal($"{Answers}:-, {Looks}:3, {Says}:-, {Shares}:4", BoardOf(saved));
        Assert.Equal("مع زميل", Text(Card(saved, Shares).GetProperty("result"), "note"));

        // It is his by now, so he clears it when he means to.
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, page, Record(Blank(Own(r.Iep, Shares)))));
        Assert.Equal($"{Answers}:-, {Looks}:3, {Says}:-, {Shares}:-", BoardOf(saved));
    }

    [Theory]
    [InlineData("NoHelp")]
    [InlineData("Gestural")]
    [InlineData("Verbal")]
    [InlineData("Visual")]
    [InlineData("Modelling")]
    [InlineData("Physical")]
    public async Task HelpGiven_IsOneOfSix_AndNeverOfARating(string help)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        JsonElement saved = await ReadAsync(TryRecordAsync(
            r.Mohamed, r.Sessions[0], Record(Count(Own(r.Iep, Says), 4, help), Percent(Own(r.Iep, Answers), 5, 10, help))));

        Assert.Equal((help, help),
            (Text(Card(saved, Says).GetProperty("result"), "helpGiven"), Text(Card(saved, Answers).GetProperty("result"), "helpGiven")));
        Assert.Equal(50m, NumberOf(Card(saved, Answers).GetProperty("result"), "percentage"));
        JsonElement refused = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(
            new { objectiveId = Id(Own(r.Iep, Looks)), score = 5, helpGiven = help })), HttpStatusCode.BadRequest);
        Assert.Equal((HelpOnRating, Id(Own(r.Iep, Looks))), (Text(refused, "code"), refused.GetProperty("objectiveId").GetGuid()));
    }

    [Fact]
    public async Task AResultThatDoesNotFit_IsRefused_AndNothingOfTheRecordIsSaved()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 2))));
        string before = (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetRawText();
        (Guid looks, Guid says, Guid answers) = (Id(Own(r.Iep, Looks)), Id(Own(r.Iep, Says)), Id(Own(r.Iep, Answers)));

        // The shape of another type, two shapes at once, half of one, and a note or help without a result.
        foreach (object wrong in new object[]
        {
            new { objectiveId = looks, quantity = 3 }, new { objectiveId = looks, score = 3, correct = 1, attempts = 2 }, new { objectiveId = looks, note = "نص" },
            new { objectiveId = looks, helpGiven = "Verbal" }, new { objectiveId = says, helpGiven = "Verbal" }, new { objectiveId = answers, note = "نص" },
            new { objectiveId = says, score = 3 }, new { objectiveId = says, correct = 1, attempts = 2 },
            new { objectiveId = answers, quantity = 3 }, new { objectiveId = answers, correct = 1 }, new { objectiveId = answers, attempts = 4 },
        })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, WrongMeasure, TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf(Today, 99, "نص", null, wrong)));
        }

        foreach ((object wrong, string field) in new (object, string)[]
        {
            (new { objectiveId = looks, score = 11 }, "score"), (new { objectiveId = looks, score = -1 }, "score"),
            (new { objectiveId = says, quantity = -1 }, "quantity"), (new { objectiveId = says, quantity = 1_000_001 }, "quantity"),
            (new { objectiveId = answers, correct = 0, attempts = 0 }, "attempts"), (new { objectiveId = answers, correct = 4, attempts = 3 }, "correct"),
            (new { objectiveId = answers, correct = -1, attempts = 3 }, "correct"), (new { objectiveId = says, quantity = 1, helpGiven = "Shouting" }, "helpGiven"),
            (new { objectiveId = says, quantity = 1, helpGiven = "1" }, "helpGiven"), (new { objectiveId = looks, score = 1, note = new string('x', 2001) }, "note"),
            (new { score = 1 }, "objectiveId"),
        })
        {
            await AssertInvalidOfRecordAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(wrong)), field);
        }

        // One result for each objective, and a list that is left out is no empty one.
        await AssertInvalidOfRecordAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 1), Score(Own(r.Iep, Looks), 2))), "results");
        await AssertInvalidOfRecordAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], new { heldDate = Today }), "results");
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.objectives.not_found",
            TryRecordAsync(r.Mohamed, r.Sessions[0], Record(new { objectiveId = Guid.CreateVersion7(), score = 1 })));
        Assert.Equal(before, (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetRawText());

        // The edges fit.
        JsonElement saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(
            Score(Own(r.Iep, Looks), 10), Count(Own(r.Iep, Says), 1_000_000), Percent(Own(r.Iep, Answers), 1, 1))));
        Assert.Equal($"{Answers}:1/1, {Looks}:10, {Says}:1000000", BoardOf(saved));
    }

    [Fact]
    public async Task AProvider_RecordsTheObjectivesTheyAreResponsibleFor_AndNeverWipesTheResultOfAnother()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Huda, r.Sessions[0]));
        JsonElement refused = await ReadAsync(
            TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Shares), 4))), HttpStatusCode.Forbidden);
        Assert.Equal(("iep.session_results.not_yours", Id(Own(r.Iep, Shares))), (Text(refused, "code"), refused.GetProperty("objectiveId").GetGuid()));

        await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], Record(Score(Own(r.Iep, Shares), 4, "مع زميل"), Score(Own(r.Iep, Looks), 3))));

        // It is on his board, to read. Left out it stays, and so it does when his page sends it back.
        JsonElement read = await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        Assert.Equal($"{Answers}:-, {Looks}:3, {Says}:-, {Shares}:4!", BoardOf(read));
        Assert.Equal("NotYours", Text(Card(read, Shares), "notRecordedBecause"));
        Assert.True(IsNull(Card(read, Looks), "notRecordedBecause"));
        JsonElement saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Count(Own(r.Iep, Says), 2))));
        Assert.Equal($"{Answers}:-, {Looks}:3, {Says}:2, {Shares}:4!", BoardOf(saved));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Shares), 4, "مع زميل"), Score(Own(r.Iep, Looks), 1))));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.session_results.not_yours",
            TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Shares), 5, "مع زميل"))));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.session_results.not_yours",
            TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Shares), 4))));

        // To clear it is to change it. A Supervisor does.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.session_results.not_yours",
            TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Blank(Own(r.Iep, Shares)))));
        saved = await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], Record(Blank(Own(r.Iep, Shares)))));
        Assert.Equal($"{Answers}:-, {Looks}:1, {Says}:2, {Shares}:-", BoardOf(saved));
    }

    [Fact]
    public async Task APendingObjective_AndOneWithoutAResponsiblePerson_GetNoResult()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement iep = await PendingOfAsync(r.World, r.Mohamed, r.Iep, "Waits its turn");
        iep = await ObjectiveOfAsync(r.World, r.Huda, iep, "Has nobody");

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_results.pending",
                TryRecordAsync(client, r.Sessions[0], Record(Score(Own(iep, "Waits its turn"), 4))));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.session_results.no_responsible",
            TryRecordAsync(r.Huda, r.Sessions[0], Record(Score(Own(iep, "Has nobody"), 4))));

        // The Pending one is on no board, and the other on that of a Supervisor, who can name somebody.
        JsonElement read = await ReadSessionAsync(r.Huda, r.Sessions[0]);
        Assert.Equal($"{Answers}:-, Has nobody:-!, {Looks}:-, {Says}:-, {Shares}:-", BoardOf(read));
        Assert.Equal("NoResponsible", Text(Card(read, "Has nobody"), "notRecordedBecause"));
        Assert.Equal($"{Answers}:-, {Looks}:-, {Says}:-", BoardOf(await ReadSessionAsync(r.Mohamed, r.Sessions[0])));

        await ReadAsync(TryGiveToAsync(r.Huda, iep, Own(iep, "Has nobody"), r.World.MohamedId));
        await ReadAsync(TryApproveObjectiveAsync(r.Huda, iep, Own(iep, "Waits its turn")));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(iep, "Waits its turn"), 4), Score(Own(iep, "Has nobody"), 4))));
    }

    [Theory]
    [InlineData("Stopped", "iep.session_results.stopped")]
    [InlineData("Mastered", "iep.session_results.mastered")]
    public async Task AStoppedOrMasteredObjective_StaysOnTheBoardToRead_AndKeepsTheResultThatItHad(string status, string code)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 6))));
        if (status == "Stopped")
        {
            await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));
        }
        else
        {
            // No route masters one yet.
            await Factory.ExecuteAsync("update iep.iep_objectives set \"Status\" = 'Mastered' where \"Id\" = @id", ("id", Id(Own(r.Iep, Looks))));
        }

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda })
        {
            JsonElement blank = Card(await ReadSessionAsync(client, r.Sessions[1]), Looks);
            Assert.Equal((status, status, false), (Text(blank, "status"), Text(blank, "notRecordedBecause"), Is(blank, "canRecord")));
            await AssertRefusedAsync(HttpStatusCode.Conflict, code, TryRecordAsync(client, r.Sessions[1], Record(Score(Own(r.Iep, Looks), 6))));
            await AssertRefusedAsync(HttpStatusCode.Conflict, code, TryRecordAsync(client, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 7))));
            await AssertRefusedAsync(HttpStatusCode.Conflict, code, TryRecordAsync(client, r.Sessions[0], Record(Blank(Own(r.Iep, Looks)))));
            await ReadAsync(TryRecordAsync(client, r.Sessions[1], Record(Blank(Own(r.Iep, Looks)))));

            // Left out or sent as it is, it stays.
            await ReadAsync(TryRecordAsync(client, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 6))));
            Assert.Equal(6, Number(Card(await ReadAsync(TryRecordAsync(client, r.Sessions[0], Record())), Looks).GetProperty("result"), "score"));
        }
    }

    [Fact]
    public async Task TheHeldDate_IsFromTheStartOfTheIepToToday_InTheBranch_AndTheMinutesFitInADay()
    {
        // 01:00 in Riyadh, when it is still the 14th in UTC.
        MoveToDate(Today, 1);
        using Recording r = await RecordingAtOneAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.held_in_future",
            TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf(Wednesday, 45, null, null)));
        JsonElement refused = await ReadAsync(
            TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf("2030-01-14", 45, null, null)), HttpStatusCode.BadRequest);
        Assert.Equal(("iep.sessions.held_before_start", Today), (Text(refused, "code"), Text(refused, "startDate")));
        foreach (int minutes in new[] { 0, -5, 1441 })
        {
            await AssertInvalidOfRecordAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf(Today, minutes, null, null)), "actualMinutes");
        }

        // Two days later both days fit, and the planned date stays for the Supervisor to compare.
        MoveToDate(Thursday, 1);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], RecordOf(Today, 1, null, null)));
        JsonElement saved = await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], RecordOf(Thursday, 1440, null, null)));
        Assert.Equal((Wednesday, Thursday), (Text(saved, "plannedDate"), Text(saved, "heldDate")));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.held_in_future",
            TrySignSessionAsync(mohamed, r.Sessions[0], RecordOf("2030-01-18", 45, null, null), finishLater: true));
        Assert.Equal([(Wednesday, Thursday)], OnDays(await WeekAsync(huda, r.Iep)).Select(s => (Text(s.Session, "plannedDate"), Text(s.Session, "heldDate"))));
    }

    [Fact]
    public async Task ItRunsUntilItIsSavedForLater_AndNoSaveStartsItAgain()
    {
        using Recording r = await RecordingAsync();
        string since = (await StartedAsync()).GetProperty("runningSince").GetRawText();

        JsonElement saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 1)), keepRunning: true));
        Assert.Equal(since, saved.GetProperty("runningSince").GetRawText());
        JsonElement stopped = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 1))));
        Assert.True(IsNull(stopped, "runningSince"));
        Assert.NotEqual(Version(saved), Version(stopped));
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 2)), keepRunning: true));
        Assert.Equal(("Draft", true), (Text(saved, "status"), IsNull(saved, "runningSince")));

        async Task<JsonElement> StartedAsync()
        {
            await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
            return await ReadSessionAsync(r.Mohamed, r.Sessions[0]);
        }
    }

    [Fact]
    public async Task TheVersion_MovesWithEveryChange_AlsoOfAResultAlone_AndNotWithoutOne()
    {
        using Recording r = await RecordingAsync();
        JsonElement started = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        JsonElement first = await SaveAsync(started, Score(Own(r.Iep, Looks), 1));
        JsonElement second = await SaveAsync(first, Score(Own(r.Iep, Looks), 2));
        JsonElement cleared = await SaveAsync(second, Blank(Own(r.Iep, Looks)));
        Assert.Equal(4, new[] { started, first, second, cleared }.Select(Version).Distinct().Count());
        Assert.Equal(Version(cleared), Version(await SaveAsync(cleared)));

        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryRecordAsync(r.Mohamed, started, Record(), keepRunning: true, Version(second)));

        Task<JsonElement> SaveAsync(JsonElement over, params object[] results) =>
            ReadAsync(TryRecordAsync(r.Mohamed, over, Record(results), keepRunning: true, Version(over)));
    }

    [Fact]
    public async Task OfTwoWhoSaveOverTheSameVersion_TheSecondIsRefused()
    {
        using Recording r = await RecordingAsync();
        JsonElement draft = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        HttpResponseMessage[] answers = await InTurnAsync(
            r.World, () => TryRecordAsync(r.Mohamed, draft, Record(Score(Own(r.Iep, Looks), 3)), keepRunning: true, Version(draft)),
            () => TryRecordAsync(r.Huda, draft, Record(Score(Own(r.Iep, Looks), 8)), keepRunning: true, Version(draft)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
        Assert.Equal(3, Number(Card(await ReadSessionAsync(r.Huda, draft), Looks).GetProperty("result"), "score"));
    }

    [Fact]
    public async Task TheHistory_HasALineOnlyWhenSomebodyElseGoesOn_AndNeverSaysWhatWasRecorded()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        int lines = (await HistoryAsync(r.Huda, r.Iep)).Length;
        object record = RecordOf(Today, 33, "SECRET-NOTE", "SECRET-NOTE", Score(Own(r.Iep, Looks), 9, "SECRET-NOTE"));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], record, keepRunning: true));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], record));
        Assert.Equal(lines, (await HistoryAsync(r.Huda, r.Iep)).Length);

        // The same once more is no change, also by somebody else.
        await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], record));
        Assert.Equal(lines, (await HistoryAsync(r.Huda, r.Iep)).Length);
        Assert.Equal("huda", NameOf((await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 8))))).GetProperty("recordedBy")));
        await ReadAsync(TryRecordAsync(r.Huda, r.Sessions[0], record));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record()));

        JsonElement[] history = await HistoryAsync(r.Rami, r.Iep);
        Assert.Equal(lines + 2, history.Length);
        Assert.Equal(["SessionRecorded", "SessionRecorded", "SessionStarted"], KindsOf(history, 3));
        Assert.Equal((r.World.MohamedId, "huda"), (Id(history[0].GetProperty("by")), NameOf(history[1].GetProperty("by"))));
        (string? field, string? before, string? after) = Assert.Single(ChangesOf(history[0]));
        Assert.Equal(("session", null), (field, before));
        Assert.True(after!.StartsWith("Entry SPEECH (", StringComparison.Ordinal) && after.EndsWith("), 1", StringComparison.Ordinal), after);
        Assert.DoesNotContain("SECRET", string.Concat(history.Select(h => h.GetRawText())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnObjectiveWithAResult_KeepsItsMeasurementTypeAndItsUnit_UntilTheResultIsCleared()
    {
        using Recording r = await RecordingAsync();
        (JsonElement looks, JsonElement says) = (Own(r.Iep, Looks), Own(r.Iep, Says));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(looks, 5), Count(says, 5))));

        foreach (HttpClient client in new[] { r.Huda, r.Mohamed })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, MeasureInUse,
                TryEditObjectiveAsync(client, r.Iep, looks, v => (v["measurementType"], v["target"]) = ("PercentCorrect", 80)));
            await AssertRefusedAsync(HttpStatusCode.Conflict, MeasureInUse, TryEditObjectiveAsync(client, r.Iep, says, v => v["unit"]!["en"] = "sentences"));
        }

        // The rest of it changes, and so does an objective without a result.
        await ReadAsync(TryEditObjectiveAsync(r.Huda, r.Iep, looks, v => v["target"] = 9));
        await ReadAsync(TryEditObjectiveAsync(r.Huda, r.Iep, says, v => (v["target"], v["direction"]) = (3, "LowerIsBetter")));
        await ReadAsync(TryEditObjectiveAsync(r.Huda, r.Iep, Own(r.Iep, Shares), v => (v["measurementType"], v["target"]) = ("PercentCorrect", 80)));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Blank(looks))));
        await ReadAsync(TryEditObjectiveAsync(r.Huda, r.Iep, looks, v => (v["measurementType"], v["target"]) = ("PercentCorrect", 80)));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Percent(looks, 1, 2))));
    }

    /// <summary>Only the lock of the student's IEPs keeps the unit: the database has nothing for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFirstResult_AndAnotherUnitAtOnce_NeverChangeTheUnitOfAResult(bool resultFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement says = Own(r.Iep, Says);
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Func<Task<HttpResponseMessage>> record = () => TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Count(says, 5)));
        Func<Task<HttpResponseMessage>> edit = () => TryEditObjectiveAsync(r.Huda, r.Iep, says, v => v["unit"]!["en"] = "sentences");

        HttpResponseMessage[] answers = await InTurnAsync(r.World, resultFirst ? [record, edit] : [edit, record]);

        await ReadAsync(Task.FromResult(answers[0]));
        if (resultFirst)
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, MeasureInUse, Task.FromResult(answers[1]));
        }
        else
        {
            await ReadAsync(Task.FromResult(answers[1]));
        }

        JsonElement card = Card(await ReadSessionAsync(r.Mohamed, r.Sessions[0]), Says);
        Assert.Equal((resultFirst ? "words" : "sentences", 5m), (Both(card.GetProperty("unit")).En, NumberOf(card.GetProperty("result"), "quantity")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, MeasureInUse,
            TryEditObjectiveAsync(r.Huda, r.Iep, says, v => v["unit"]!["en"] = "letters"));
    }

    /// <summary>What must always hold, whatever writes it.</summary>
    [Fact]
    public async Task TheDatabase_KeepsTheShapeOfAResultAndOfASession()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5), Count(Own(r.Iep, Says), 5), Percent(Own(r.Iep, Answers), 1, 2))));
        foreach (string change in new[]
        {
            "\"Score\" = 11 where \"MeasurementType\" = 'Rating'", "\"Score\" = null where \"MeasurementType\" = 'Rating'",
            "\"HelpGiven\" = 'Verbal' where \"MeasurementType\" = 'Rating'", "\"Quantity\" = 1 where \"MeasurementType\" = 'Rating'",
            "\"Quantity\" = -1 where \"MeasurementType\" = 'Quantity'", "\"Quantity\" = null where \"MeasurementType\" = 'Quantity'",
            "\"Correct\" = 3 where \"MeasurementType\" = 'PercentCorrect'", "\"Attempts\" = null where \"MeasurementType\" = 'PercentCorrect'",
            "(\"Correct\", \"Attempts\") = (0, 0) where \"MeasurementType\" = 'PercentCorrect'",
        })
        {
            await AssertKeptAsync("ck_iep_session_results_shape", $"update iep.iep_session_results set {change}");
        }

        await AssertKeptAsync("PK_iep_session_results", "insert into iep.iep_session_results select * from iep.iep_session_results");
        await AssertKeptAsync("FK_iep_session_results_measure", "update iep.iep_objectives set \"MeasurementType\" = 'Quantity' where \"MeasurementType\" = 'PercentCorrect'");
        foreach ((string constraint, string change) in new[]
        {
            ("ck_iep_sessions_planned", "\"SessionNote\" = 'x' where \"Status\" = 'Planned'"),
            ("ck_iep_sessions_planned", "\"HeldDate\" = now() where \"Status\" = 'Planned'"),
            ("ck_iep_sessions_running", "\"RunningSince\" = now() where \"Status\" = 'Planned'"),
            ("ck_iep_sessions_recorded", "\"RecordedBy\" = null where \"Status\" = 'Draft'"),
            ("ck_iep_sessions_signed", "\"Status\" = 'Incomplete' where \"Status\" = 'Draft'"),
            ("ck_iep_sessions_signed", "\"SignedBy\" = \"ProviderId\", \"SignedAt\" = now() where \"Status\" = 'Draft'"),
            ("ck_iep_sessions_complete", "\"Status\" = 'Complete', \"HeldDate\" = null, \"SignedBy\" = \"ProviderId\", \"SignedAt\" = now() where \"Status\" = 'Draft'"),
            ("ck_iep_sessions_complete", "\"CompletedBy\" = \"ProviderId\", \"CompletedAt\" = now() where \"Status\" = 'Draft'"),
            ("ck_iep_sessions_actual_minutes", "\"ActualMinutes\" = 0 where \"Status\" = 'Draft'"),
        })
        {
            await AssertKeptAsync(constraint, $"update iep.iep_sessions set {change}");
        }

        async Task AssertKeptAsync(string constraint, string sql)
        {
            PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(sql));
            Assert.Equal((constraint, sql), (refused.ConstraintName, sql));
        }
    }

    /// <summary>The same as <see cref="SessionRecordTestBase.RecordingAsync"/>, which moves the clock to ten o'clock, some hours before that.</summary>
    private async Task<Recording> RecordingAtOneAsync()
    {
        SectionWorld w = await SectionWorldAsync();
        HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        return new Recording(w, rami, await Factory.UserIdAsync("rami@masara.test"), iep, service, await SessionsOfAsync(w.Huda, iep, service));
    }

    /// <summary>The answer names this field of the record, wherever in it that is.</summary>
    private static async Task AssertInvalidOfRecordAsync(Task<HttpResponseMessage> request, string field)
    {
        JsonElement refused = await ReadAsync(request, HttpStatusCode.BadRequest);
        Assert.Equal("validation.failed", Text(refused, "code"));
        Assert.All(refused.GetProperty("errors").EnumerateArray(), e => Assert.EndsWith(field, Text(e, "field"), StringComparison.Ordinal));
    }
}
