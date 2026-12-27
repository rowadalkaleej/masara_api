using System.Globalization;
using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: a session that is recorded some days after it was held, and one whose day passes. With the mutable clock.</summary>
public sealed class EntryAndNeedsRecordingTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    [Theory]
    [InlineData("2030-01-22", false)] // day 7
    [InlineData("2030-01-23", true)] // day 8
    public async Task EnteredMoreThanSevenDaysAfterItWasHeld_ItIsMarked(string signedOn, bool isLate)
    {
        using Recording r = await RecordingAsync();
        MoveToDate(signedOn, 23);
        using HttpClient mohamed = await MohamedAsync();
        JsonElement draft = await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TryRecordAsync(mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5))));

        // Before the signature there is no day of entry.
        Assert.False(Is(draft, "isEnteredLate") || Is(await ReadSessionAsync(mohamed, draft), "isEnteredLate"));
        JsonElement signed = await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5))));

        Assert.Equal((Today, isLate), (Text(signed, "heldDate"), Is(signed, "isEnteredLate")));
        Assert.Equal(signedOn, signed.GetProperty("signedAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(3)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        using HttpClient rami = await LaterAsync("rami");
        Assert.Equal(isLate, Is((await SessionsOfAsync(rami, r.Iep, r.Service))[0], "isEnteredLate"));

        // It does not become late by waiting, and saying that it was held later puts it right.
        MoveToDate("2030-02-01", 10);
        using HttpClient huda = await LaterAsync("huda");
        Assert.Equal(isLate, Is(await ReadSessionAsync(huda, r.Sessions[0]), "isEnteredLate"));
        JsonElement changed = await ReadAsync(TryChangeSessionAsync(huda, r.Sessions[0], RecordOf(signedOn, 45, null, null)));
        Assert.False(Is(changed, "isEnteredLate"));
    }

    /// <summary>01:00 on day 8 in Riyadh, when it is still day 7 in UTC.</summary>
    [Fact]
    public async Task TheDayOfEntry_IsThatInTheBranch()
    {
        using Recording r = await RecordingAsync();
        MoveToDate("2030-01-23", 1);
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));

        Assert.True(Is(await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5)))), "isEnteredLate"));
    }

    [Fact]
    public async Task AnyPastDaySinceTheIepBecameActive_IsRecorded_WithoutACutOff()
    {
        using Recording r = await RecordingAsync();

        // The last day of the grace period: twenty days after the first one.
        MoveToDate("2030-02-04", 10);
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.held_before_start", TrySignSessionAsync(
            mohamed, r.Sessions[0], RecordOf("2030-01-14", 45, null, null, Score(Own(r.Iep, Looks), 5))));

        JsonElement signed = await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5))));

        Assert.Equal(("Complete", Today, true), (Text(signed, "status"), Text(signed, "heldDate"), Is(signed, "isEnteredLate")));
    }

    [Fact]
    public async Task APlannedSessionWhoseDayPasses_NeedsRecording_ForEveryReader_AndNothingElseChanges()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Thursday));
        MoveToDate(Wednesday, 23);
        using (HttpClient mohamed = await MohamedAsync())
        {
            Assert.False(Is(await ReadSessionAsync(mohamed, r.Sessions[0]), "needsRecording"));
            Assert.Empty(await ItemsAsync(mohamed, NeedingAction));
        }

        uint version = Version((await SessionsAsync("huda"))[0]);
        int lines = await LinesAsync();
        MoveToDate(Thursday, 1);
        await RunJobAsync("iep.completions");

        foreach (string name in new[] { "huda", "rami" })
        {
            Assert.Equal([(1, "Planned", true), (2, "Planned", false), (3, "Planned", false), (4, "Planned", false)],
                (await SessionsAsync(name)).Select(s => (NumberIn(s), Text(s, "status"), Is(s, "needsRecording"))));
        }

        using HttpClient later = await MohamedAsync();
        Assert.Equal(1, NumberIn(Assert.Single(await ItemsAsync(later, NeedingAction)).GetProperty("session")));
        JsonElement read = await ReadSessionAsync(later, r.Sessions[0]);
        Assert.Equal((version, true, true), (Version(read), Is(read, "needsRecording"), Is(read, "canStart")));
        Assert.Equal(lines, await LinesAsync());

        // On an IEP that ended nothing needs recording.
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryCancelIepAsync(huda, r.Iep));
        Assert.False(Is(await ReadSessionAsync(huda, r.Sessions[0]), "needsRecording"));

        async Task<JsonElement[]> SessionsAsync(string name)
        {
            using HttpClient client = await LaterAsync(name);
            return await SessionsOfAsync(client, r.Iep, r.Service);
        }

        async Task<int> LinesAsync()
        {
            using HttpClient client = await LaterAsync("huda");
            return (await HistoryAsync(client, r.Iep)).Length;
        }
    }
}
