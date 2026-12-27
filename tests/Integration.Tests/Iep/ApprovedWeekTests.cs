using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: an approved week is changed at once, each change is logged, and its teacher is told. A week that is over does not change.
/// </summary>
public sealed class ApprovedWeekTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    private const string ChangedLink = $"/iep/sessions?week={LastSunday}";

    [Fact]
    public async Task EachChange_IsOnTheSessionAtOnce_AndInTheLogWithWhatItWasBefore()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement item = ItemWith(await ApproveWeekAsync(p.Huda), 1);
        int lines = (await HistoryAsync(p.Huda, p.Iep)).Length;

        JsonElement moved = await ReadAsync(TryChangeAsync(p.Layla, item, Thursday, blue, "High", Version(item)));
        Assert.Equal("Approved", StateOfWeek(moved));
        Assert.Equal((Thursday, "High"), await PlanOfAsync(p, 1));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryChangeAsync(p.Huda, item, Wednesday, version: Version(item)));

        await ReadAsync(TryChangeAsync(p.Huda, item, Thursday, null, "Low"));
        JsonElement placed = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday, blue));
        Assert.Equal((2, false), (NumberIn(placed), Is(placed, "isDraft")));
        Assert.Equal((Wednesday, "Normal"), await PlanOfAsync(p, 2));
        await ReadAsync(TryTakeOutAsync(p.Huda, item));

        // Without a day it keeps its priority alone.
        Assert.Equal((null, "Low"), await PlanOfAsync(p, 1));
        Assert.Equal($"2@{Wednesday}", LineOf(await ScheduleAsync(p.Huda)));

        JsonElement[] log = await ChangesOfWeekAsync(p.Huda);
        Assert.Equal(
            [
                ("Removed", "huda", 1, $"{Thursday}//Low", "//Low"),
                ("Placed", "huda", 2, "//Normal", $"{Wednesday}/Blue/Normal"),
                ("Changed", "huda", 1, $"{Thursday}/Blue/High", $"{Thursday}//Low"),
                ("Changed", "layla", 1, $"{Wednesday}//Normal", $"{Thursday}/Blue/High"),
            ],
            log.Select(LoggedOf));
        Assert.All(log, c => Assert.Equal(
            (p.World.Student, "Entry SPEECH", p.MohamedId),
            (Id(c.GetProperty("student")), Text(c.GetProperty("service"), "en"), Id(c.GetProperty("teacher")))));
        Assert.All(log, c => Assert.StartsWith(Today, Text(c, "at"), StringComparison.Ordinal));

        // The history of the IEP has the days alone, as before.
        JsonElement[] history = await HistoryAsync(p.Mohamed, p.Iep);
        Assert.Equal(
            [("plannedDate", Thursday, null), ("plannedDate", null, Wednesday), ("plannedDate", Wednesday, Thursday)],
            history.Take(history.Length - lines).SelectMany(ChangesOf));
    }

    [Fact]
    public async Task TheLog_ComesInPages_AndKeepsASessionThatIsGone_AndTheNameOfARoom()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await ReadAsync(TryApproveWeekAsync(p.Huda, Wednesday));
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday, blue));
        await ReadAsync(TryTakeOutAsync(p.Huda, item));
        await SendAsync(p.Huda, HttpMethod.Put, $"{SchoolWorld.Rooms(Riyadh)}/{blue}", new { name = "Green" }, HttpStatusCode.OK);
        await Factory.ExecuteAsync("delete from iep.iep_sessions where \"Id\" = @id", ("id", SessionOf(item)));

        JsonElement page = await GetAsync(p.Huda, ScheduleUrl($"/changes?week={Wednesday}&page=2&pageSize=1"));

        Assert.Equal((2, 2), (Number(page, "totalCount"), Number(page, "page")));
        Assert.Equal(("Placed", "huda", 1, "//Normal", $"{Wednesday}/Blue/Normal"), LoggedOf(Assert.Single(page.GetProperty("items").EnumerateArray().ToArray())));
        Assert.Empty(await ChangesOfWeekAsync(p.Huda, NextMonday));
        Assert.Empty(await ItemsAsync(p.World.Omar, ScheduleUrl($"/changes?week={Wednesday}", Jeddah)));
    }

    [Fact]
    public async Task TheTeacher_HasOneMessageForAWeek_UntilTheyReadIt()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement item = ItemWith(await ApproveWeekAsync(p.Huda), 1);
        await ReadAsync(TryApproveWeekAsync(p.Huda, NextMonday));

        await ReadAsync(TryChangeAsync(p.Huda, item, Thursday));
        await DrainOutboxAsync();
        await ReadAsync(TryChangeAsync(p.Huda, item, Thursday, priority: "High"));
        await ReadAsync(TryChangeAsync(p.Huda, item, Wednesday));
        await DrainOutboxAsync();
        JsonElement told = Assert.Single(await ToldAsync(p.Mohamed, ChangedKey));
        Assert.Equal(ChangedLink, Text(told, "link"));

        // On another day it is still the same message. Another week has one of its own.
        MoveToDate(Wednesday, 7);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryChangeAsync(huda, item, Thursday));
        await PlaceAsync(huda, p.Service, NextMonday);
        await DrainOutboxAsync();
        JsonElement[] all = await ToldAsync(mohamed, ChangedKey);
        Assert.Equal([$"/iep/sessions?week={NextSunday}", ChangedLink], all.Select(n => Text(n, "link")));

        await SendAsync(mohamed, HttpMethod.Post, $"/api/v1/notifications/me/{Id(all[1])}/read", null, HttpStatusCode.NoContent);
        await ReadAsync(TryChangeAsync(huda, item, Thursday, priority: "Low"));
        await DrainOutboxAsync();
        Assert.Equal(3, (await ToldAsync(mohamed, ChangedKey)).Length);

        // In the app only.
        Assert.Equal(0, await Factory.ScalarAsync<long>(
            """
            select count(*) from notifications.deliveries d join notifications.notifications n on n."Id" = d."NotificationId"
            where n."TemplateKey" = 'iep.class_schedule_changed' and d."Channel" <> 1
            """));
    }

    [Fact]
    public async Task WhoMadeTheChange_IsNotTold_AndNeitherIsATeacherWhoseSessionsStay()
    {
        using Planned p = await PlannedAsync();
        (HttpClient Client, Guid Id, JsonElement Service) rami = await RamiAsync(p);
        using HttpClient ramis = rami.Client;
        await Factory.ExecuteAsync(
            """
            update iep.iep_session_services set "ProviderId" = @huda where "Id" = @speech;
            update iep.iep_sessions set "ProviderId" = @huda where "SessionServiceId" = @speech
            """,
            ("huda", await HudaIdAsync()), ("speech", p.Service));
        await ReadAsync(TryApproveWeekAsync(p.Huda, Wednesday));

        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(p.Huda, ChangedKey));

        await ReadAsync(TryChangeAsync(p.Layla, item, Thursday));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(p.Huda, ChangedKey));
        Assert.Empty(await ToldAsync(ramis, ChangedKey));
        Assert.Empty(await ToldAsync(p.Mohamed, ChangedKey));
    }

    [Fact]
    public async Task AnotherOrder_IsOneLineForTheTeachersDay()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement[] items = ItemsOfWeek(await ApproveWeekAsync(p.Huda));

        JsonElement ordered = await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, SessionOf(items[1]), SessionOf(items[0])));
        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, SessionOf(items[1]), SessionOf(items[0])));

        Assert.Equal([2, 1], ordered.GetProperty("around").EnumerateArray().Select(NumberIn));
        JsonElement line = Assert.Single(await ChangesOfWeekAsync(p.Huda));
        Assert.Equal(("OrderChanged", Wednesday, p.MohamedId), (Text(line, "kind"), Text(line, "orderedDay"), Id(line.GetProperty("teacher"))));
        Assert.True(IsNull(line, "student") && IsNull(line, "sessionId") && IsNull(line, "before") && IsNull(line, "after"));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(p.Mohamed, ChangedKey));
    }

    [Fact]
    public async Task AChange_ObeysTheSameChecks_ButNotForWhatStays()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement[] items = ItemsOfWeek(await ApproveWeekAsync(p.Huda));
        await SetLengthAsync(p.Huda, 60);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);

        // Sessions in force say no problem here. They keep their day, and leave it for one that fits.
        Assert.Empty(ProblemsIn(await ScheduleAsync(p.Huda)));
        await ReadAsync(TryChangeAsync(p.Huda, items[0], Wednesday, priority: "High"));
        await AssertRefusedAsync(TeacherAbsent, TryPlaceAsync(p.Huda, p.Service, Wednesday));
        await ReadAsync(TryChangeAsync(p.Huda, items[0], Thursday));
        await AssertRefusedAsync(TeacherFull, TryChangeAsync(p.Huda, items[1], Thursday));
        Assert.Equal($"1@{Thursday} 2@{Wednesday}", LineOf(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task InTheCurrentWeek_ASessionOfAPastDay_OnlyGoesToALaterOne()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Today);
        await ApproveWeekAsync(p.Huda);
        MoveToDate(Wednesday, 8);
        using HttpClient huda = await LaterAsync("huda");
        JsonElement item = ItemWith(await ScheduleAsync(huda), 1);
        Assert.True(Is(item, "canChange"));

        await AssertRefusedAsync(DayPast, TryChangeAsync(huda, item, Today, priority: "High"));
        await AssertRefusedAsync(DayPast, TryChangeAsync(huda, item, Yesterday));
        await AssertRefusedAsync(DayPast, TryOrderAsync(huda, p.MohamedId, Today, SessionOf(item)));

        Assert.Equal(Thursday, Text(ItemOfEdit(await ReadAsync(TryChangeAsync(huda, item, Thursday, priority: "High"))), "day"));
    }

    [Fact]
    public async Task ARecordedSession_IsShownAndLocked()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Today);
        await ApproveWeekAsync(p.Huda);
        await HoldAsync(p.Mohamed, p.Iep, p.Speech, 1);

        JsonElement item = ItemWith(await ScheduleAsync(p.Huda), 1);

        Assert.Equal(("Complete", false, false), (Text(item, "status"), Is(item, "canChange"), Is(item, "canRemove")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryChangeAsync(p.Huda, item, Thursday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryTakeOutAsync(p.Huda, item));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWeekThatIsOver_IsNotChangedInAnyWay(bool isApproved)
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Thursday);
        if (isApproved)
        {
            await ApproveWeekAsync(p.Huda);
        }

        // On Thursday evening it is not over yet, and at midnight in Riyadh it is, when it is still Thursday in UTC.
        MoveToDate(Thursday, 23);
        using (HttpClient thursday = await LaterAsync("huda"))
        {
            Assert.False(Is(HeaderOf(await ScheduleAsync(thursday, Thursday)), "isOver"));
        }

        MoveToDate("2030-01-18", 1);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient layla = await Factory.SignInAsync("layla@masara.test", NewPassword);
        JsonElement week = await ScheduleAsync(huda, Thursday);
        JsonElement item = Assert.Single(ItemsOfWeek(week));
        Assert.Equal((true, false, false), (Is(HeaderOf(week), "isOver"), Is(item, "canChange"), Is(item, "canRemove")));

        foreach (HttpClient supervisor in new[] { huda, layla })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryPlaceAsync(supervisor, p.Service, Thursday));
            await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryChangeAsync(supervisor, item, Thursday, priority: "High"));
            await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryTakeOutAsync(supervisor, item));
            await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryOrderAsync(supervisor, p.MohamedId, Thursday, SessionOf(item)));
            await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryApproveWeekAsync(supervisor, Thursday, VersionOf(week)));
        }

        Assert.Equal(week.GetRawText(), (await ScheduleAsync(huda, Thursday)).GetRawText());
    }

    /// <summary>The planned date and the priority as Mohamed reads them.</summary>
    private static async Task<(string? Day, string? Priority)> PlanOfAsync(Planned p, int number)
    {
        JsonElement session = (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech)).Single(s => NumberIn(s) == number);
        return (Text(session, "plannedDate"), Text(session, "priority"));
    }

    private static (string? Kind, string? By, int? Number, string Before, string After) LoggedOf(JsonElement change) => (
        Text(change, "kind"), NameOf(change.GetProperty("by")), Number(change, "number"), Written(change.GetProperty("before")), Written(change.GetProperty("after")));

    private static string Written(JsonElement plan) => $"{Text(plan, "day")}/{Text(plan, "room")}/{Text(plan, "priority")}";
}
