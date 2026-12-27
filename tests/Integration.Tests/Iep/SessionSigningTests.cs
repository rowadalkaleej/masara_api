using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 89: signing a session, what is missing, "Save and complete", and that a Complete one no longer changes.</summary>
public sealed class SessionSigningTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string NotSigned = "iep.sessions.not_signed";
    private const string AlreadySigned = "iep.sessions.already_signed";

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // it says only what to do when something is missing
    public async Task SignedWithNothingMissing_ItIsComplete_WithTheLastTapsAndWhoSigned(bool finishLater)
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));

        JsonElement signed = await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 9)), finishLater));

        Assert.Equal(("Complete", r.World.MohamedId), (Text(signed, "status"), Id(signed.GetProperty("signedBy"))));
        Assert.InRange(signed.GetProperty("signedAt").GetDateTimeOffset(), InRiyadh.AddMinutes(-5), InRiyadh);
        Assert.True(IsNull(signed, "completedBy") && IsNull(signed, "completedAt") && IsNull(signed, "runningSince"));
        Assert.Empty(MissingIn(signed));

        // He can propose a change of it, so the ones that he may record are on it too. Who only reads has those that were worked on.
        Assert.Equal($"{Answers}:-, {Looks}:9, {Says}:-", BoardOf(signed));
        Assert.Equal($"{Looks}:9!", BoardOf(await ReadSessionAsync(r.Rami, signed)));
        Assert.True(IsNull(Card(signed, Looks), "notRecordedBecause"));
        Assert.Equal((false, false, false, false),
            (Is(signed, "canRecord"), Is(signed, "canSign"), Is(signed, "canComplete"), Is(signed, "canUndoStart")));
        JsonElement line = (await HistoryAsync(r.Rami, r.Iep))[0];
        Assert.Equal(("SessionSigned", r.World.MohamedId), (Text(line, "kind"), Id(line.GetProperty("by"))));
        Assert.Equal([("status", "Draft", "Complete")], ChangesOf(line));
    }

    [Fact]
    public async Task SignedWithSomethingMissing_IsRefusedWithTheList_AndNothingIsSaved()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 1)), keepRunning: true));
        string before = (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetRawText();
        int lines = (await HistoryAsync(r.Huda, r.Iep)).Length;

        foreach ((object record, string[] missing) in new (object, string[])[]
        {
            (Record(Blank(Own(r.Iep, Looks))), ["Result"]),
            (RecordOf(null, 45, "نص", null, Score(Own(r.Iep, Looks), 2)), ["HeldDate"]),
            (RecordOf(Today, null, null, null, Score(Own(r.Iep, Looks), 2)), ["ActualMinutes"]),
            (RecordOf(null, null, null, null, Blank(Own(r.Iep, Looks))), ["Result", "HeldDate", "ActualMinutes"]),
        })
        {
            JsonElement refused = await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], record), HttpStatusCode.Conflict);
            Assert.Equal(MissingCode, Text(refused, "code"));
            Assert.Equal(missing, MissingIn(refused));
        }

        // A result that is refused takes the signature with it.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.session_results.not_yours", TrySignSessionAsync(
            r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 2), Score(Own(r.Iep, Shares), 2)), finishLater: true));
        Assert.Equal(before, (await ReadSessionAsync(r.Mohamed, r.Sessions[0])).GetRawText());
        Assert.Equal(lines, (await HistoryAsync(r.Huda, r.Iep)).Length);
    }

    [Fact]
    public async Task FinishedLater_ItIsIncomplete_AndOnlySaveAndCompleteMakesItComplete_WhileTheSignatureStays()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotSigned, TryCompleteSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 2))));

        JsonElement signed = await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], RecordOf(Today, null, null, null), finishLater: true));
        Assert.Equal(("Incomplete", r.World.MohamedId, true), (Text(signed, "status"), Id(signed.GetProperty("signedBy")), IsNull(signed, "runningSince")));
        Assert.Equal(["Result", "ActualMinutes"], MissingIn(signed));
        Assert.Equal((true, false, true), (Is(signed, "canRecord"), Is(signed, "canSign"), Is(signed, "canComplete")));
        Assert.Equal([("status", "Draft", "Incomplete")], ChangesOf((await HistoryAsync(r.Huda, r.Iep))[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, AlreadySigned, TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record()));

        // Something is still missing: nothing of it is saved.
        JsonElement refused = await ReadAsync(TryCompleteSessionAsync(
            r.Mohamed, r.Sessions[0], RecordOf(Today, null, null, null, Score(Own(r.Iep, Looks), 2))), HttpStatusCode.Conflict);
        Assert.Equal(MissingCode, Text(refused, "code"));
        Assert.Equal(["ActualMinutes"], MissingIn(refused));
        Assert.Equal(["Result", "ActualMinutes"], MissingIn(await ReadSessionAsync(r.Mohamed, r.Sessions[0])));

        // The last missing thing completes nothing by itself, and it is still changed freely.
        JsonElement saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 2)), keepRunning: true));
        Assert.Equal(("Incomplete", true), (Text(saved, "status"), IsNull(saved, "runningSince")));
        Assert.Empty(MissingIn(saved));
        saved = await ReadAsync(TryRecordAsync(r.Mohamed, r.Sessions[0], RecordOf(Today, 30, "نص", null, Score(Own(r.Iep, Looks), 3))));
        Assert.Equal("Incomplete", Text(saved, "status"));

        JsonElement complete = await ReadAsync(TryCompleteSessionAsync(r.Huda, saved, Record(Score(Own(r.Iep, Looks), 4)), Version(saved)));

        Assert.Equal(("Complete", $"{Answers}:-, {Looks}:4, {Says}:-, {Shares}:-"), (Text(complete, "status"), BoardOf(complete)));
        Assert.Equal((r.World.MohamedId, "huda", "huda"), (Id(complete.GetProperty("signedBy")), NameOf(complete.GetProperty("completedBy")),
            NameOf(complete.GetProperty("recordedBy"))));
        Assert.Equal(saved.GetProperty("signedAt").GetRawText(), complete.GetProperty("signedAt").GetRawText());
        Assert.InRange(complete.GetProperty("completedAt").GetDateTimeOffset(), complete.GetProperty("signedAt").GetDateTimeOffset(), InRiyadh);
        JsonElement[] history = await HistoryAsync(r.Huda, r.Iep);
        Assert.Equal(["SessionCompleted", "SessionSigned", "SessionStarted"], KindsOf(history, 3));
        Assert.Equal([("status", "Incomplete", "Complete")], ChangesOf(history[0]));
    }

    [Fact]
    public async Task ACompleteSession_RefusesEveryChange_ForEverybody()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 9))));
        string before = (await ReadSessionAsync(r.Huda, r.Sessions[0])).GetRawText();

        foreach (HttpClient client in new[] { r.Mohamed, r.Huda, r.World.Layla })
        {
            object record = Record(Score(Own(r.Iep, Looks), 1));
            await AssertRefusedAsync(HttpStatusCode.Conflict, IsComplete, TryRecordAsync(client, r.Sessions[0], record));
            await AssertRefusedAsync(HttpStatusCode.Conflict, IsComplete, TrySignSessionAsync(client, r.Sessions[0], record));
            await AssertRefusedAsync(HttpStatusCode.Conflict, IsComplete, TryCompleteSessionAsync(client, r.Sessions[0], record));
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_draft", TryUndoAsync(client, r.Sessions[0]));
            await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.already_started", TryStartAsync(client, r.Sessions[0]));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_planned", TryPlanAsync(r.Huda, r.Sessions[0], Thursday));
        Assert.Equal(before, (await ReadSessionAsync(r.Huda, r.Sessions[0])).GetRawText());
    }

    [Fact]
    public async Task ACompleteSession_ChangesWhereItsObjectivesStand_AndNothingElseOnTheIep()
    {
        using Recording r = await RecordingAsync();
        JsonElement before = await OnlyIepAsync(r.Huda, r.World.Student);

        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 10), Count(Own(r.Iep, Says), 100))));

        JsonElement after = await OnlyIepAsync(r.Huda, r.World.Student);
        Assert.Equal(["InProgress", "InProgress", "NotStarted", "NotStarted"], new[] { Looks, Says, Answers, Shares }.Select(o => Text(Own(after, o), "status")));
        Assert.Equal(WithoutStandings(before), WithoutStandings(after));
    }

    /// <summary>All that the IEP says, but for the status and the progress of its objectives.</summary>
    private static string WithoutStandings(JsonElement iep)
    {
        JsonNode all = JsonNode.Parse(iep.GetRawText())!;
        foreach (JsonNode? objective in all["skillServices"]!.AsArray().SelectMany(g => g!["objectives"]!.AsArray()))
        {
            Assert.True(objective!.AsObject().Remove("status") && objective.AsObject().Remove("progress"));
        }

        return all.ToJsonString();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASave_AndASignatureAtOnce_NeverLoseWhatTheFirstOneDid(bool signFirst)
    {
        using Recording r = await RecordingAsync();
        JsonElement draft = await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Func<Task<HttpResponseMessage>> sign =
            () => TrySignSessionAsync(r.Mohamed, draft, Record(Score(Own(r.Iep, Looks), 9)), version: Version(draft));
        Func<Task<HttpResponseMessage>> save =
            () => TryRecordAsync(r.Mohamed, draft, Record(Score(Own(r.Iep, Looks), 1)), keepRunning: true, Version(draft));

        HttpResponseMessage[] answers = await InTurnAsync(r.World, signFirst ? [sign, save] : [save, sign]);

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, signFirst ? IsComplete : Conflict, Task.FromResult(answers[1]));
        JsonElement read = await ReadSessionAsync(r.Mohamed, draft);
        Assert.Equal((signFirst ? "Complete" : "Draft", signFirst ? 9 : 1),
            (Text(read, "status"), Number(Card(read, Looks).GetProperty("result"), "score")));
    }
}
