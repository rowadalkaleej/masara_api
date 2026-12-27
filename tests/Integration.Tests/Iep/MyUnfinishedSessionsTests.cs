using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 89: the caller's Draft and Incomplete sessions over all students, and what they can start next.</summary>
public sealed class MyUnfinishedSessionsTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string Mine = "/api/v1/iep/sessions/mine";

    [Fact]
    public async Task TheDraftsComeFirst_AndThenTheIncompleteOnesWithWhatIsMissing_InPages()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Wednesday), (3, Today));
        MoveToDate(Wednesday, 10);
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient huda = await LaterAsync("huda");
        Assert.Empty(await ItemsAsync(mohamed, Unfinished));

        // The first is Incomplete, and the last Complete. A Supervisor started the third, and it is still Mohamed's.
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], RecordOf(Today, null, null, null), finishLater: true));
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TryStartAsync(huda, r.Sessions[2]));
        await ReadAsync(TryRecordAsync(huda, r.Sessions[2], Record()));
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[3]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[3], Record(Score(Own(r.Iep, Looks), 5))));

        JsonElement[] items = await ItemsAsync(mohamed, Unfinished);

        // Of the Drafts, that of yesterday is before that of today.
        Assert.Equal([(3, "Draft", Today), (2, "Draft", Wednesday), (1, "Incomplete", Today)], items.Select(i => i.GetProperty("session"))
            .Select(s => (NumberIn(s), Text(s, "status"), Text(s, "heldDate"))));
        Assert.All(items, i => Assert.Equal((r.World.Student, Id(r.Iep), true, true), (Id(i.GetProperty("student")), i.GetProperty("iepId").GetGuid(),
            Is(i.GetProperty("session"), "canRecord"), Is(i.GetProperty("session"), "isMine"))));
        Assert.Equal([true, false, true], items.Select(i => IsNull(i, "runningSince")));
        Assert.Equal([true, true, false], items.Select(i => IsNull(i, "missing")));
        Assert.Equal(["Result", "ActualMinutes"], MissingIn(items[2]));

        JsonElement second = await GetAsync(mohamed, $"{Unfinished}?page=2&pageSize=2");
        Assert.Equal(3, Number(second, "totalCount"));
        Assert.Equal(1, NumberIn(Assert.Single(second.GetProperty("items").EnumerateArray().ToArray()).GetProperty("session")));
        Assert.Empty(await ItemsAsync(mohamed, $"{Unfinished}?page=9"));

        // Nobody else has them: a Supervisor is not their provider.
        Assert.Empty(await ItemsAsync(huda, Unfinished));
    }

    [Fact]
    public async Task OnlyOfAnActiveIep_WhileTheCallerIsOnTheCareTeam()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Assert.Single(await ItemsAsync(r.Mohamed, Unfinished));

        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.Empty(await ItemsAsync(r.Mohamed, Unfinished));
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));
        Assert.Single(await ItemsAsync(r.Mohamed, Unfinished));

        // It stays under his name, also when somebody else gives the service, until he leaves.
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));
        Assert.Single(await ItemsAsync(r.Mohamed, Unfinished));
        Assert.Empty(await ItemsAsync(r.Rami, Unfinished));
        await RemoveMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        Assert.Empty(await ItemsAsync(r.Mohamed, Unfinished));
    }

    [Fact]
    public async Task MyOwn_HasTheNextPlannedSessionWithoutADay_OfEachService()
    {
        using Recording r = await RecordingAsync();
        JsonElement iep = await AddSessionAsync(r.Huda, r.Iep, Session(await ServiceAsync(r.World, "MOTOR"), r.World.MohamedId));
        await AddSessionAsync(r.Huda, iep, Session(await ServiceAsync(r.World, "PLAY"), r.RamiId));
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[1]));

        JsonElement mine = Assert.Single(await ItemsAsync(r.Mohamed, Mine));

        // The first of SPEECH has a day and the second is a Draft.
        Assert.Equal([("Entry MOTOR", 1), ("Entry SPEECH", 3)], NextWithoutDay(mine));
        Assert.All(mine.GetProperty("nextWithoutDay").EnumerateArray(), s => Assert.True(Is(s, "canStart") && IsNull(s, "plannedDate")));
        Assert.Equal([1], mine.GetProperty("next").EnumerateArray().Select(NumberIn));
        Assert.Equal([("Entry PLAY", 1)], NextWithoutDay(Assert.Single(await ItemsAsync(r.Rami, Mine))));

        static IEnumerable<(string?, int)> NextWithoutDay(JsonElement of) =>
            of.GetProperty("nextWithoutDay").EnumerateArray().Select(s => (Text(s.GetProperty("service"), "nameEn"), NumberIn(s)));
    }

    [Fact]
    public async Task BothLists_AskTheSameQueries_HoweverManySessionsThereAre()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, 40));
        JsonElement[] sessions = await SessionsOfAsync(r.Huda, r.Iep, r.Service);
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[0]));
        await ItemsAsync(r.Mohamed, Unfinished);
        await ItemsAsync(r.Mohamed, Mine);
        using QueryCounter queries = new();
        Assert.Single(await ItemsAsync(r.Mohamed, Unfinished));
        int unfinished = queries.Count;
        queries.Reset();
        await ItemsAsync(r.Mohamed, Mine);
        int mine = queries.Count;
        foreach (JsonElement session in sessions[1..6])
        {
            await ReadAsync(TryStartAsync(r.Mohamed, session));
        }

        // Once before it counts: the check of his session is cached for a few seconds only.
        await ItemsAsync(r.Mohamed, Unfinished);
        queries.Reset();
        Assert.Equal(6, (await ItemsAsync(r.Mohamed, Unfinished)).Length);
        Assert.Equal(unfinished, queries.Count);
        queries.Reset();
        await ItemsAsync(r.Mohamed, Mine);
        Assert.Equal(mine, queries.Count);
    }
}
