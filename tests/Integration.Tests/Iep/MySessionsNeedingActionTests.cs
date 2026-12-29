using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issues 89 and 91: the caller's sessions that need recording, are a Draft or are Incomplete, over all students, and what they can start
/// next.</summary>
public sealed class MySessionsNeedingActionTests(ApiFactory factory) : SessionFileTestBase(factory)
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

        // The day of the third was yesterday, and that of the second is today.
        Assert.Equal([3], (await ItemsAsync(mohamed, NeedingAction)).Select(i => NumberIn(i.GetProperty("session"))));

        // The first is Incomplete, and the last Complete. A Supervisor started the third, and it is still Mohamed's.
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], RecordOf(Today, null, null, null), finishLater: true));
        await ReadAsync(TryStartAsync(huda, r.Sessions[2]));
        await ReadAsync(TryRecordAsync(huda, r.Sessions[2], Record()));
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[3]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[3], Record(Score(Own(r.Iep, Looks), 5))));
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));

        JsonElement[] items = await ItemsAsync(mohamed, NeedingAction);

        // Of the Drafts, that of yesterday is before that of today.
        Assert.Equal([(3, "Draft", Today), (2, "Draft", Wednesday), (1, "Incomplete", Today)], items.Select(i => i.GetProperty("session"))
            .Select(s => (NumberIn(s), Text(s, "status"), Text(s, "heldDate"))));
        Assert.All(items, i => Assert.Equal((r.World.Student, Id(r.Iep), true, true), (Id(i.GetProperty("student")), i.GetProperty("iepId").GetGuid(),
            Is(i.GetProperty("session"), "canRecord"), Is(i.GetProperty("session"), "isMine"))));
        Assert.Equal([true, false, true], items.Select(i => IsNull(i, "runningSince")));
        Assert.Equal([true, true, false], items.Select(i => IsNull(i, "missing")));
        Assert.Equal(["Result", "ActualMinutes"], MissingIn(items[2]));

        JsonElement second = await GetAsync(mohamed, $"{NeedingAction}?page=2&pageSize=2");
        Assert.Equal(3, Number(second, "totalCount"));
        Assert.Equal(1, NumberIn(Assert.Single(second.GetProperty("items").EnumerateArray().ToArray()).GetProperty("session")));
        Assert.Empty(await ItemsAsync(mohamed, $"{NeedingAction}?page=9"));

        // Nobody else has them: a Supervisor does not hold them.
        Assert.Empty(await ItemsAsync(huda, NeedingAction));
    }

    [Fact]
    public async Task ThoseThatNeedRecording_ComeFirst_WhatWasPlannedLongestAgoBeforeTheRest()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Thursday), (2, Wednesday), (3, NextSunday));
        MoveToDate(NextSunday, 10);
        using HttpClient mohamed = await MohamedAsync();
        await StartAndLeaveAsync(mohamed, r.Sessions[3]);

        // The planned day of the third is today, which has not passed.
        JsonElement[] items = await ItemsAsync(mohamed, NeedingAction);

        Assert.Equal([(2, "Planned", true), (1, "Planned", true), (4, "Draft", false)], items.Select(i => i.GetProperty("session"))
            .Select(s => (NumberIn(s), Text(s, "status"), Is(s, "needsRecording"))));
        Assert.All(items[..2], i => Assert.True(IsNull(i, "missing") && IsNull(i, "runningSince") && Is(i.GetProperty("session"), "canStart")));
        Assert.Equal(3, Number(await GetAsync(mohamed, $"{NeedingAction}?pageSize=1"), "totalCount"));

        // Recording it, or saying that it was not held, takes it off.
        await ReadAsync(TryNotHeldAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[0]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[0], Record(Score(Own(r.Iep, Looks), 5))));
        Assert.Equal([4], (await ItemsAsync(mohamed, NeedingAction)).Select(i => NumberIn(i.GetProperty("session"))));
    }

    [Fact]
    public async Task ASession_IsInTheListsOfWhoHoldsIt_AndNamesTheProvider()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Wednesday));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[0], r.RamiId));

        JsonElement rami = Assert.Single(await ItemsAsync(r.Rami, Mine));
        Assert.Equal((1, 1), (Number(rami, "sessions"), Number(rami, "withDay")));
        JsonElement next = Assert.Single(rami.GetProperty("next").EnumerateArray().ToArray());
        Assert.Equal((r.World.MohamedId, r.RamiId, true), (Id(next.GetProperty("provider")), Id(next.GetProperty("substitute")), Is(next, "isMine")));
        Assert.Equal(3, Number(Assert.Single(await ItemsAsync(r.Mohamed, Mine)), "sessions"));

        // On the day after, each has their own one to record.
        MoveToDate(Thursday, 10);
        using HttpClient later = await LaterAsync("rami");
        using HttpClient mohamed = await MohamedAsync();
        Assert.Equal([1], await NeedingAsync(later));
        Assert.Equal([2], await NeedingAsync(mohamed));
        await ReadAsync(TryStartAsync(later, r.Sessions[0]));
        Assert.Equal([1], await NeedingAsync(later));
        Assert.Equal([2], await NeedingAsync(mohamed));

        static async Task<IEnumerable<int>> NeedingAsync(HttpClient client) =>
            (await ItemsAsync(client, NeedingAction)).Select(i => NumberIn(i.GetProperty("session")));
    }

    [Fact]
    public async Task OnlyOfAnActiveIep_WhileTheCallerIsOnTheCareTeam()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Assert.Single(await ItemsAsync(r.Mohamed, NeedingAction));

        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        Assert.Empty(await ItemsAsync(r.Mohamed, NeedingAction));
        await ReadAsync(TryReopenAsync(r.Huda, r.Iep, End));
        Assert.Single(await ItemsAsync(r.Mohamed, NeedingAction));

        // It stays under his name, also when somebody else gives the service, until he leaves.
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, UrlOf(r.Service, "/provider"), new { providerId = r.RamiId }));
        Assert.Single(await ItemsAsync(r.Mohamed, NeedingAction));
        Assert.Empty(await ItemsAsync(r.Rami, NeedingAction));
        await RemoveMemberAsync(r.Huda, r.World.Student, r.World.MohamedId);
        Assert.Empty(await ItemsAsync(r.Mohamed, NeedingAction));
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
    public async Task MyOwn_HasOnlyPlannedSessionsInWhatComesNext_AndCountsNoOthers()
    {
        using Recording r = await RecordingAsync();
        await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, 6));
        JsonElement[] sessions = await SessionsOfAsync(r.Huda, r.Iep, r.Service);
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Today), (2, Wednesday), (3, Thursday), (4, NextSunday));
        foreach (int index in new[] { 0, 1, 2, 4 })
        {
            await StartAndLeaveAsync(r.Mohamed, sessions[index]);
        }

        // The first is a Draft, like the fifth, which has no day. The second is Incomplete and the third Complete.
        await ReadAsync(TrySignSessionAsync(r.Mohamed, sessions[1], Record(), finishLater: true));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, sessions[2], Record(Score(Own(r.Iep, Looks), 5))));

        JsonElement mine = Assert.Single(await ItemsAsync(r.Mohamed, Mine));

        Assert.Equal((6, 1, 1), (Number(mine, "sessions"), Number(mine, "withDay"), Number(mine, "withoutDay")));
        Assert.Equal([4], mine.GetProperty("next").EnumerateArray().Select(NumberIn));
        Assert.Equal([6], mine.GetProperty("nextWithoutDay").EnumerateArray().Select(NumberIn));
        Assert.Equal([1, 2, 5], (await ItemsAsync(r.Mohamed, NeedingAction)).Select(i => NumberIn(i.GetProperty("session"))).Order());
    }

    [Fact]
    public async Task BothLists_AskTheSameQueries_HoweverManySessionsThereAre()
    {
        using Recording r = await AskedAsync();
        await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, 40));
        JsonElement[] sessions = await SessionsOfAsync(r.Huda, r.Iep, r.Service);
        await LeaveIncompleteAsync(sessions[0]);
        await StartAndLeaveAsync(r.Mohamed, sessions[6]);
        await ItemsAsync(r.Mohamed, NeedingAction);
        await ItemsAsync(r.Mohamed, Mine);
        using QueryCounter queries = new();
        Assert.Equal(2, (await ItemsAsync(r.Mohamed, NeedingAction)).Length);
        int needingAction = queries.Count;
        queries.Reset();
        await ItemsAsync(r.Mohamed, Mine);
        int mine = queries.Count;
        foreach (JsonElement session in sessions[1..6])
        {
            await LeaveIncompleteAsync(session);
        }

        // Once before it counts: the check of his session is cached for a few seconds only.
        await ItemsAsync(r.Mohamed, NeedingAction);
        queries.Reset();
        JsonElement[] items = await ItemsAsync(r.Mohamed, NeedingAction);
        Assert.Equal(needingAction, queries.Count);
        Assert.Equal(7, items.Length);
        Assert.All(items[1..], i => Assert.Equal(["Result", "Answer", "File"], MissingIn(i)));
        queries.Reset();
        await ItemsAsync(r.Mohamed, Mine);
        Assert.Equal(mine, queries.Count);

        // With an answer and a file that it has, and one of each that it needs.
        async Task LeaveIncompleteAsync(JsonElement session)
        {
            session = await ReadAsync(TryStartAsync(r.Mohamed, session));
            await AddFileAsync(r.Mohamed, session, "Photo");
            await ReadAsync(TryRequireFileAsync(r.Huda, session, "Video"));
            await ReadAsync(TrySignSessionAsync(r.Mohamed, session, Answered(session, [(Slept, "نعم")]), finishLater: true));
        }
    }
}
