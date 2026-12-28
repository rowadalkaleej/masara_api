using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 95: the Today list and the week of who holds sessions. A session is written with its number, and with a star when it is one of the
/// other student.</summary>
public sealed class MyDayTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    private const string MyToday = "/api/v1/iep/sessions/mine/today";
    private const string MyWeek = "/api/v1/iep/sessions/mine/week";

    private static readonly int[] TheLastFirst = [4, 3, 2, 1];

    // ---- the Today list

    [Fact]
    public async Task ThoseOfToday_ComeByPriorityAndOrder_AndThenThoseOfEarlierDays_TheOldestFirst()
    {
        using Planned p = await PlannedAsync();
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 8));
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Thursday, priority: "Low");
        await PlaceAsync(p.Huda, p.Service, Thursday, blue);
        await PlaceAsync(p.Huda, p.Service, Thursday);
        await PlaceAsync(p.Huda, p.Service, Thursday, priority: "High");
        await ApproveWeekAsync(p.Huda, Thursday);
        await PlanAsync(p.Huda, p.Iep, p.Speech, (5, Wednesday), (6, Today), (7, NextSunday));

        // The number 3 goes before the number 2.
        JsonElement week = await ScheduleAsync(p.Huda, Thursday);
        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Thursday, [.. TheLastFirst.Select(n => SessionOf(ItemWith(week, n)))]));
        MoveToDate(Thursday, 10);
        using HttpClient mohamed = await MohamedAsync();

        JsonElement today = await GetAsync(mohamed, MyToday);

        Assert.Equal((Thursday, 6, "4 3 2 1 6 5"), (Text(today, "today"), Number(today, "left"), LineIn(today, p.World.Student)));
        Assert.Empty(ListIn(today, "running"));
        Assert.Empty(ListIn(today, "leftOpen"));
        Assert.Empty(ListIn(today, "done"));
        JsonElement second = LeftIn(today)[2];
        JsonElement session = second.GetProperty("session");
        Assert.Equal(
            (p.World.Student, Thursday, 45, "Normal", "Entry SPEECH", "Blue"),
            (Id(second.GetProperty("student")), Text(session, "plannedDate"), Number(session, "minutes") ?? 0, Text(session, "priority"),
                Text(session.GetProperty("service"), "nameEn"), Text(second.GetProperty("room"), "name")));
        Assert.All(LeftIn(today), row =>
        {
            JsonElement of = row.GetProperty("session");
            Assert.True(Is(of, "canStart") && Is(of, "canEnterAsHeld") && Is(of, "canMarkNotHeld"));
            Assert.Empty(row.GetProperty("blockedBy").EnumerateArray());
        });

        // The order is a suggestion only: the last one starts, on another day than it was planned for.
        JsonElement started = await ReadAsync(TryStartAsync(mohamed, LeftIn(today)[^1].GetProperty("session")));
        Assert.Equal((5, Wednesday, Thursday), (NumberIn(started), Text(started, "plannedDate"), Text(started, "heldDate")));
        today = await GetAsync(mohamed, MyToday);
        JsonElement running = Assert.Single(ListIn(today, "running"));
        Assert.Equal((5, 5, true), (Number(today, "left"), NumberIn(running.GetProperty("session")), IsNull(running, "groupId")));
        // The database keeps a moment to the microsecond.
        Assert.Equal(started.GetProperty("runningSince").GetDateTimeOffset(), running.GetProperty("runningSince").GetDateTimeOffset(),
            TimeSpan.FromMicroseconds(1));
    }

    [Fact]
    public async Task WhoseStudentOrRoomIsBusy_GoesLastWithTheReason_AndNoneStartsWhileTheCallerRunsOne()
    {
        using Recording r = await RecordingAsync();
        (_, Guid copy, _) = await CopyForAnotherStudentAsync(r.World, r.Iep, "1800000002");
        JsonElement other = await GetAsync(r.Huda, IepUrl(copy));
        JsonElement service = Assert.Single(SessionServices(other));
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Today));
        await PlanAsync(r.Huda, other, service, (2, Today));
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Today));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[3], r.RamiId));
        Assert.Equal("1 2* 2", LineIn(await GetAsync(r.Mohamed, MyToday), r.World.Student));

        // Salem is with Rami.
        await ReadAsync(TryStartAsync(r.Rami, r.Sessions[3]));
        JsonElement today = await GetAsync(r.Mohamed, MyToday);
        Assert.Equal((3, "2* 1 2"), (Number(today, "left"), LineIn(today, r.World.Student)));
        Assert.Equal(["true ", "false iep.sessions.student_busy", "false iep.sessions.student_busy"], LeftIn(today).Select(StartOf));
        Assert.All(LeftIn(today), row => Assert.True(Is(row.GetProperty("session"), "canEnterAsHeld") && Is(row.GetProperty("session"), "canMarkNotHeld")));
        Assert.Empty(ListIn(today, "running"));
        await ReadAsync(TryRecordAsync(r.Rami, r.Sessions[3], Record()));

        // Now Mohamed is with the other one. That alone moves nothing.
        await ReadAsync(TryStartAsync(r.Mohamed, (await SessionsOfAsync(r.Huda, other, service))[0]));
        today = await GetAsync(r.Mohamed, MyToday);
        Assert.Equal("1 2 2*", LineIn(today, r.World.Student));
        Assert.Equal(
            ["false iep.sessions.teacher_busy", "false iep.sessions.teacher_busy", "false iep.sessions.student_busy iep.sessions.teacher_busy"],
            LeftIn(today).Select(StartOf));

        static string StartOf(JsonElement row) =>
            $"{(Is(row.GetProperty("session"), "canStart") ? "true" : "false")} {string.Join(' ', Strings(row, "blockedBy"))}";
    }

    [Fact]
    public async Task OneThatWasNotRun_StaysForTheNextDays_AndWhatIsFinishedLeavesTheCount()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Wednesday), (2, Today), (3, Today), (4, Today));
        await CompleteAsync(r, 1);
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[2]));

        JsonElement today = await GetAsync(r.Mohamed, MyToday);
        Assert.Equal((1, "4", "2 3"), (Number(today, "left"), LineIn(today, r.World.Student), LineIn(today, r.World.Student, "done")));
        Assert.Equal(["Complete", "NotHeld"], ListIn(today, "done").Select(d => Text(d.GetProperty("session"), "status")));

        // The next day nobody has said anything of the number 4, and it comes after that of the day.
        MoveToDate(Wednesday, 10);
        using HttpClient mohamed = await MohamedAsync();
        today = await GetAsync(mohamed, MyToday);
        Assert.Equal((2, "1 4", ""), (Number(today, "left"), LineIn(today, r.World.Student), LineIn(today, r.World.Student, "done")));
        Assert.Equal("Planned", Text(await ReadSessionAsync(mohamed, r.Sessions[3]), "status"));

        // A Draft is neither left nor done. One of an earlier day that is marked today is done today.
        await StartAndLeaveAsync(mohamed, r.Sessions[0]);
        await ReadAsync(TryNotHeldAsync(mohamed, r.Sessions[3]));
        today = await GetAsync(mohamed, MyToday);
        Assert.Equal((0, "", "4"), (Number(today, "left"), LineIn(today, r.World.Student), LineIn(today, r.World.Student, "done")));
    }

    [Fact]
    public async Task OneThatWasLeftOpenTooLong_StandsApart_AndIsNotTheRunningOne()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Today));
        await ReadAsync(TryStartAsync(r.Mohamed, r.Sessions[0]));
        Factory.Clock.Advance(TimeSpan.FromMinutes(90));
        using HttpClient mohamed = await MohamedAsync();

        JsonElement today = await GetAsync(mohamed, MyToday);

        Assert.Empty(ListIn(today, "running"));
        JsonElement open = Assert.Single(ListIn(today, "leftOpen"));
        Assert.Equal((1, true), (NumberIn(open.GetProperty("session")), Is(open, "isLeftOpenTooLong")));
        Assert.True(Is(Assert.Single(LeftIn(today)).GetProperty("session"), "canStart"));
    }

    // ---- the week

    [Fact]
    public async Task TheWeek_HasTheCallersSessionsOfAnyStatus_WithTheirRoomAndTheirPlaceInTheDay()
    {
        using Planned p = await PlannedAsync();
        (HttpClient ramis, _, JsonElement motor) = await RamiAsync(p);
        using HttpClient rami = ramis;
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue, "High");
        await PlaceAsync(p.Huda, Id(motor), Wednesday);
        await ApproveWeekAsync(p.Huda);
        JsonElement[] sessions = await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech);
        await ReadAsync(TryNotHeldAsync(p.Mohamed, sessions[0]));
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, NextMonday));

        // One without a planned date stands on the day on which it was held.
        await HoldAsync(p.Mohamed, p.Iep, p.Speech, 4);

        JsonElement week = await GetAsync(p.Mohamed, MyWeek);

        Assert.Equal((Today, LastSunday, Thursday), (Text(week, "today"), Text(week, "startDate"), Text(week, "endDate")));
        Assert.Equal(
            [(LastSunday, null, ""), (Yesterday, null, ""), (Today, null, "1:4:Complete:"), (Wednesday, null, "1:2:Planned:Blue 2:1:NotHeld:"), (Thursday, "إجازة", "")],
            DaysIn(week));
        Assert.Equal((Wednesday, "1:1:Planned:"), DaysIn(await GetAsync(rami, MyWeek)).Where(d => d.Sessions.Length > 0).Select(d => (d.Date, d.Sessions)).Single());
        week = await GetAsync(p.Mohamed, $"{MyWeek}?week={NextThursday}");
        Assert.Equal((NextSunday, "1:3:Planned:"), (Text(week, "startDate"), Assert.Single(DaysIn(week), d => d.Sessions.Length > 0).Sessions));
        await AssertInvalidAsync(p.Mohamed.GetAsync(TestApi.Url($"{MyWeek}?week=0001-01-01")), "week");

        static (string? Date, string? DayOff, string Sessions)[] DaysIn(JsonElement of) =>
        [
            .. of.GetProperty("days").EnumerateArray().Select(d => (Text(d, "date"), Text(d, "dayOffName"), string.Join(' ', ListIn(d).Select(s =>
                $"{Number(s, "position")}:{NumberIn(s.GetProperty("session"))}:{Text(s.GetProperty("session"), "status")}:{(IsNull(s, "room") ? "" : Text(s.GetProperty("room"), "name"))}")))),
        ];
    }

    // ---- both

    /// <summary>A Supervisor can date one from the IEP while the week is a draft. That one counts at once.</summary>
    [Fact]
    public async Task NeitherSaysAnythingOfADraft_AndADateFromTheIepIsThereAtOnce()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, Today));
        string[] before = [(await GetAsync(p.Mohamed, MyToday)).GetRawText(), (await GetAsync(p.Mohamed, MyWeek)).GetRawText()];
        Assert.Equal("3", LineIn(await GetAsync(p.Mohamed, MyToday), p.World.Student));

        await PlaceAsync(p.Huda, p.Service, Today, await RoomAsync(p.Huda, "Blue"), "High");
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        string[] after = [(await GetAsync(p.Mohamed, MyToday)).GetRawText(), (await GetAsync(p.Mohamed, MyWeek)).GetRawText()];
        Assert.Equal(before, after);
        await ApproveWeekAsync(p.Huda);
        Assert.Equal("1 3", LineIn(await GetAsync(p.Mohamed, MyToday), p.World.Student));
    }

    [Fact]
    public async Task EachHasTheirOwn_AndWhoHoldsNoneHasNothing()
    {
        using Recording r = await RecordingAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Today), (2, Today));
        await ReadAsync(TrySubstituteAsync(r.Huda, r.Sessions[1], r.RamiId));

        Assert.Equal("1", LineIn(await GetAsync(r.Mohamed, MyToday), r.World.Student));
        Assert.Equal("2", LineIn(await GetAsync(r.Rami, MyToday), r.World.Student));
        foreach (HttpClient none in new[] { r.Huda, sara, r.World.Ahmed, guardian })
        {
            await AssertNothingAsync(none);
        }

        // Nor who left the care team, and nobody once the IEP ended.
        await RemoveMemberAsync(r.Huda, r.World.Student, r.RamiId);
        await AssertNothingAsync(r.Rami);
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));
        await AssertNothingAsync(r.Mohamed);

        static async Task AssertNothingAsync(HttpClient client)
        {
            JsonElement today = await GetAsync(client, MyToday);
            Assert.Equal((0, 0), (Number(today, "left"), LeftIn(today).Length + ListIn(today, "done").Length + ListIn(today, "leftOpen").Length + ListIn(today, "running").Length));
            Assert.True(IsNull(today, "today"));
            Assert.Empty(ListIn(await GetAsync(client, MyWeek), "days"));
        }
    }

    [Fact]
    public async Task Both_AskTheSameQueries_HoweverManyStudentsAndSessionsThereAre()
    {
        using Recording r = await RecordingAsync();
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, Today));
        await GetAsync(r.Mohamed, MyToday);
        await GetAsync(r.Mohamed, MyWeek);
        using QueryCounter queries = new();
        await GetAsync(r.Mohamed, MyToday);
        int today = queries.Count;
        queries.Reset();
        await GetAsync(r.Mohamed, MyWeek);
        int week = queries.Count;
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Today), (3, Wednesday));
        foreach (string idNumber in new[] { "1800000002", "1800000003" })
        {
            await CopyForAnotherStudentAsync(r.World, r.Iep, idNumber);
        }

        // Once before it counts: the check of his session is cached for a few seconds only.
        await GetAsync(r.Mohamed, MyToday);
        queries.Reset();
        Assert.Equal(6, Number(await GetAsync(r.Mohamed, MyToday), "left"));
        Assert.Equal(today, queries.Count);
        queries.Reset();
        await GetAsync(r.Mohamed, MyWeek);
        Assert.Equal(week, queries.Count);
    }

    private static JsonElement[] ListIn(JsonElement of, string list = "sessions") => [.. of.GetProperty(list).EnumerateArray()];

    /// <summary>The sessions that are left. Here none is in a group, so each has a row of its own, which says the same as the session.</summary>
    private static JsonElement[] LeftIn(JsonElement today) =>
    [
        .. ListIn(today, "rows").Select(row =>
        {
            JsonElement only = Assert.Single(ListIn(row));
            Assert.True(IsNull(row, "groupId"));
            Assert.Equal(Is(only.GetProperty("session"), "canStart"), Is(row, "canStart"));
            Assert.Equal(Strings(only, "blockedBy"), Strings(row, "blockedBy"));
            return only;
        }),
    ];

    private static string LineIn(JsonElement today, Guid salem, string list = "rows") => string.Join(
        ' ', (list == "rows" ? LeftIn(today) : ListIn(today, list)).Select(s => $"{NumberIn(s.GetProperty("session"))}{(Id(s.GetProperty("student")) == salem ? "" : "*")}"));
}
