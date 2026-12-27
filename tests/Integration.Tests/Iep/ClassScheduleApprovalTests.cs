using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: the approval puts the draft on the sessions, all of it or nothing, and tells each teacher once.</summary>
public sealed class ClassScheduleApprovalTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task TheApproval_GivesEachSessionItsDayRoomAndPriority_WithOneLineInTheHistory()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await PlaceAsync(p.Huda, p.Service, Thursday, blue, "High");
        uint? version = VersionOf(await PlaceAsync(p.Huda, p.Service, Wednesday));
        int lines = (await HistoryAsync(p.Huda, p.Iep)).Length;

        // Also by the one who built it.
        JsonElement week = await ReadAsync(TryApproveWeekAsync(p.Huda, Wednesday, version));

        Assert.Equal(("Approved", "huda"), (StateOfWeek(week), NameOf(HeaderOf(week).GetProperty("approvedBy"))));
        Assert.StartsWith(Today, Text(HeaderOf(week), "approvedAt"), StringComparison.Ordinal);
        Assert.Equal($"1@{Thursday} 2@{Wednesday}", LineOf(week));
        JsonElement item = ItemWith(week, 1);
        Assert.Equal((blue, "High", true), (Id(item.GetProperty("room")), Text(item, "priority"), Is(item, "canChange")));

        // It is on the sessions, for everybody who reads the IEP.
        Assert.Equal($"1@{Thursday} 2@{Wednesday} 3 4", await LineOfAsync(p.Mohamed, p.Iep, p.Speech));
        JsonElement session = await ReadAsync(p.Mohamed.GetAsync(TestApi.Url($"/api/v1/iep/sessions/{SessionOf(item)}")));
        Assert.Equal((Thursday, "High"), (Text(session, "plannedDate"), Text(session, "priority")));
        Assert.Equal(Version(item), Version(session));

        JsonElement[] history = await HistoryAsync(p.Mohamed, p.Iep);
        Assert.Equal(lines + 1, history.Length);
        Assert.Equal(("PlannedDateChanged", "huda"), (Text(history[0], "kind"), NameOf(history[0].GetProperty("by"))));
        Assert.Equal([("plannedDate", null, Wednesday), ("plannedDate", null, Thursday)], ChangesOf(history[0]));
        Assert.Empty(await ChangesOfWeekAsync(p.Huda));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.class_schedule_places"));
    }

    [Fact]
    public async Task EachTeacherWithASession_IsToldOnce_InTheAppAndByALinkAloneOutsideIt()
    {
        using Planned p = await PlannedAsync();
        (HttpClient Client, Guid Id, JsonElement Service) rami = await RamiAsync(p);
        using HttpClient ramis = rami.Client;
        using HttpClient noor = await StaffAsync(p.World.Ahmed, "noor", Teacher, Riyadh);
        await JoinCareTeamAsync(p.World.World, "noor@masara.test");

        // One of Mohamed's has its day from the IEP, and is part of his week too.
        await PlanAsync(p.Huda, p.Iep, p.Speech, (3, Thursday));
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Thursday);
        await PlaceAsync(p.Huda, Id(rami.Service), Wednesday);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(p.Mohamed, ApprovedKey));

        await ApproveWeekAsync(p.Layla);
        await DrainOutboxAsync();

        foreach ((HttpClient teacher, int sessions) in new[] { (p.Mohamed, 3), (ramis, 1) })
        {
            JsonElement told = Assert.Single(await ToldAsync(teacher, ApprovedKey));
            Assert.Equal($"/iep/sessions?week={LastSunday}", Text(told, "link"));
            Assert.Equal($"The Class Schedule from {LastSunday} to {Thursday} was approved. Your sessions in it: {sessions}.", Text(told, "bodyEn"));
            Assert.Contains($"{sessions}", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.True(IsNull(told, "studentId"));
        }

        foreach (HttpClient other in new[] { noor, p.Huda, p.Layla })
        {
            Assert.Empty(await ToldAsync(other, ApprovedKey));
        }

        // Outside the app there is one for each, and it names nothing.
        const string outside =
            """
            from notifications.deliveries d join notifications.notifications n on n."Id" = d."NotificationId"
            where n."TemplateKey" = 'iep.class_schedule_approved' and d."Channel" <> 1
            """;
        Assert.Equal(2, await Factory.ScalarAsync<long>($"select count(*) {outside}"));
        string text = await Factory.ScalarAsync<string>($"select string_agg(distinct d.\"Body\", ' ') {outside}");
        Assert.Matches($"^https?://[^ ]+/iep/sessions\\?week={LastSunday}$", text);
    }

    [Fact]
    public async Task AnApproverWhoHoldsSessions_IsToldOfTheirOwnWeekToo()
    {
        using Planned p = await PlannedAsync();
        await Factory.ExecuteAsync(
            """update iep.iep_session_services set "ProviderId" = @huda; update iep.iep_sessions set "ProviderId" = @huda""", ("huda", await HudaIdAsync()));
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        await ApproveWeekAsync(p.Huda);
        await DrainOutboxAsync();

        Assert.Single(await ToldAsync(p.Huda, ApprovedKey));
        Assert.Empty(await ToldAsync(p.Mohamed, ApprovedKey));
    }

    [Fact]
    public async Task APlaceThatNoLongerHolds_StopsTheWholeApproval_WhichNamesEach()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Today);
        JsonElement second = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        JsonElement third = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Thursday));
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);
        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal([$"2:{TeacherAbsent}", "3:iep.sessions.day_off"], ProblemsIn(week));

        JsonElement refused = await ReadAsync(TryApproveWeekAsync(p.Huda, Wednesday, VersionOf(week)), HttpStatusCode.Conflict);

        Assert.Equal(HasProblems, Text(refused, "code"));
        Assert.Equal(
            [(SessionOf(second), p.World.Student, Wednesday, TeacherAbsent), (SessionOf(third), p.World.Student, Thursday, "iep.sessions.day_off")],
            refused.GetProperty("problems").EnumerateArray()
                .Select(r => (SessionOf(r), r.GetProperty("studentId").GetGuid(), Text(r, "day")!, Text(r, "code")!)));
        await DrainOutboxAsync();
        Assert.Equal(("Draft", "1 2 3 4"), (StateOfWeek(await ScheduleAsync(p.Huda)), await LineOfAsync(p.Huda, p.Iep, p.Speech)));
        Assert.Empty(await ToldAsync(p.Mohamed, ApprovedKey));

        await ReadAsync(TryTakeOutAsync(p.Huda, second));
        await ReadAsync(TryTakeOutAsync(p.Huda, third));
        Assert.Equal($"1@{Today}", LineOf(await ApproveWeekAsync(p.Huda)));
    }

    [Fact]
    public async Task TheApproval_IsOfTheVersionThatWasSeen()
    {
        using Planned p = await PlannedAsync();
        JsonElement seen = await PlaceAsync(p.Huda, p.Service, Wednesday);
        Assert.True(IsNull(seen, "versionBefore"));

        // The answer to a change says over which version it was, so that who made it finds out about the changes of others in between.
        JsonElement another = await PlaceAsync(p.Layla, p.Service, Wednesday);
        Assert.Equal(VersionOf(seen), another.GetProperty("versionBefore").GetUInt32());
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveWeekAsync(p.Huda, Wednesday, VersionOf(seen)));

        // Who saw a week without anything did not see this one either.
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveWeekAsync(p.Huda, Wednesday));

        // Another order is another version, and so is a place that is changed or taken out.
        uint? version = VersionOf(await ScheduleAsync(p.Huda));
        JsonElement[] items = ItemsOfWeek(await ScheduleAsync(p.Huda));
        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, SessionOf(items[1]), SessionOf(items[0])));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveWeekAsync(p.Huda, Wednesday, version));
        version = VersionOf(await ReadAsync(TryChangeAsync(p.Huda, items[0], Thursday)));
        await ReadAsync(TryTakeOutAsync(p.Huda, items[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryApproveWeekAsync(p.Huda, Wednesday, version));

        await ApproveWeekAsync(p.Huda);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.class_schedule.already_approved", TryApproveWeekAsync(p.Huda, Wednesday));
        await AssertInvalidAsync(TryApproveWeekAsync(p.Huda, null), "week");
    }

    [Fact]
    public async Task AWeekWithoutAPlace_IsApprovedToo_AndWhatIsPlacedInItAfterwardsIsInForce()
    {
        using Planned p = await PlannedAsync();
        Assert.Equal(("Approved", string.Empty), (StateOfWeek(await ReadAsync(TryApproveWeekAsync(p.Layla, NextMonday))), LineOf(await ScheduleAsync(p.Huda, NextMonday))));

        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, NextMonday));

        Assert.False(Is(item, "isDraft"));
        Assert.Equal($"1@{NextMonday} 2 3 4", await LineOfAsync(p.Mohamed, p.Iep, p.Speech));
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(p.Mohamed, ApprovedKey));

        // This week is another one, and still nobody's.
        Assert.Equal("None", StateOfWeek(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task ADraftOfTheCurrentWeek_WhoseDayHasPassed_IsNotApproved()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Today);
        MoveToDate(Wednesday, 8);
        using HttpClient huda = await LaterAsync("huda");

        JsonElement week = await ScheduleAsync(huda);
        Assert.Equal([$"1:{DayPast}"], ProblemsIn(week));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasProblems, TryApproveWeekAsync(huda, Wednesday, VersionOf(week)));

        // It goes to a later day of the week, and nowhere else.
        await AssertRefusedAsync(DayPast, TryChangeAsync(huda, ItemWith(week, 1), Today, priority: "High"));
        await ReadAsync(TryChangeAsync(huda, ItemWith(week, 1), Thursday));
        await ApproveWeekAsync(huda);
    }
}
