using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: on which day and in which Room a session can stand, and how the page learns it before it asks.</summary>
public sealed class ClassSchedulePlanningTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task ADay_IsASchoolDayFromTodayOn_WithinTheIep_AndNoDayOff()
    {
        using Planned p = await PlannedAsync();
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);

        await AssertRefusedAsync(DayPast, TryPlaceAsync(p.Huda, p.Service, Yesterday));
        await AssertRefusedAsync("iep.sessions.no_school_day", TryPlaceAsync(p.Huda, p.Service, "2030-01-18"));
        JsonElement off = await ReadAsync(TryPlaceAsync(p.Huda, p.Service, Thursday), HttpStatusCode.BadRequest);
        Assert.Equal(("iep.sessions.day_off", "إجازة"), (Text(off, "code"), Text(off, "dayOffName")));
        JsonElement after = await ReadAsync(TryPlaceAsync(p.Huda, p.Service, "2030-02-05"), HttpStatusCode.BadRequest);
        Assert.Equal(("iep.sessions.day_after_end", "2030-02-04"), (Text(after, "code"), Text(after, "lastDay")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, WeekOver, TryPlaceAsync(p.Huda, p.Service, "2030-01-08"));

        // None of these left anything.
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from iep.class_schedules"));
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Today));
        await AssertRefusedAsync("iep.sessions.day_off", TryChangeAsync(p.Huda, item, Thursday));
        Assert.Equal($"1@{Today}*", LineOf(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task ADayOnWhichTheTeacherIsAbsent_IsRefused_AndASubstituteIsTheOneWhoCounts()
    {
        using Planned p = await PlannedAsync();
        (HttpClient rami, Guid ramiId, JsonElement _) = await RamiAsync(p);
        using HttpClient ramis = rami;
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);

        await AssertRefusedAsync(TeacherAbsent, TryPlaceAsync(p.Huda, p.Service, Wednesday));
        Assert.True(DayOf(await ScheduleAsync(p.Huda), p.MohamedId, Wednesday).IsAbsent);

        await ReadAsync(TrySubstituteAsync(p.Huda, (await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[0], ramiId));
        JsonElement next = StudentIn(await ScheduleAsync(p.Huda), p.World.Student).GetProperty("services").EnumerateArray()
            .Single(s => Text(s.GetProperty("service"), "code") == "SPEECH");
        Assert.Equal((p.MohamedId, ramiId), (Id(next.GetProperty("teacher")), Id(next.GetProperty("substitute"))));
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        Assert.Equal((ramiId, true), (item.GetProperty("teacherId").GetGuid(), Is(item, "isSubstitute")));

        // The one after it is Mohamed's again.
        await AssertRefusedAsync(TeacherAbsent, TryPlaceAsync(p.Huda, p.Service, Wednesday));
    }

    [Fact]
    public async Task TheDayOfTheTeacher_HoldsTheSchoolDay_AndNotAMinuteMore()
    {
        using Planned p = await PlannedAsync();
        (_, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await SetLengthAsync(p.Huda, 90);
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        // Exactly as long as the school day.
        Assert.Equal((2, 90, false), DayOf(await PlaceAsync(p.Huda, other, Wednesday), p.MohamedId, Wednesday));

        await AssertRefusedAsync(TeacherFull, TryPlaceAsync(p.Huda, other, Wednesday));
        await PlaceAsync(p.Huda, other, Thursday);
    }

    [Fact]
    public async Task TheDayOfTheStudent_HoldsTheSchoolDay_WhoeverHoldsTheSessions()
    {
        using Planned p = await PlannedAsync();
        (HttpClient rami, Guid _, JsonElement motor) = await RamiAsync(p);
        using HttpClient ramis = rami;
        await SetLengthAsync(p.Huda, 90);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        await AssertRefusedAsync(StudentFull, TryPlaceAsync(p.Huda, Id(motor), Wednesday));
        await PlaceAsync(p.Huda, Id(motor), Thursday);
    }

    [Fact]
    public async Task TheDayOfARoom_HoldsTheSchoolDay_AndWithoutTheRoomTheSessionFits()
    {
        using Planned p = await PlannedAsync();
        using HttpClient rami = await StaffAsync(p.World.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(p.World.World, "rami@masara.test");
        (_, _, Guid other) = await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await Factory.ExecuteAsync(
            """
            update iep.iep_session_services set "ProviderId" = @rami where "Id" = @service;
            update iep.iep_sessions set "ProviderId" = @rami where "SessionServiceId" = @service
            """,
            ("rami", ramiId), ("service", other));
        (Guid blue, Guid red) = (await RoomAsync(p.Huda, "Blue"), await RoomAsync(p.Huda, "Red"));
        await SetLengthAsync(p.Huda, 90);
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);
        await PlaceAsync(p.Huda, p.Service, Wednesday, blue);

        JsonElement full = await ReadAsync(TryPlaceAsync(p.Huda, other, Wednesday, blue), HttpStatusCode.BadRequest);
        Assert.Equal((RoomFull, blue, "Blue"), (Text(full, "code"), full.GetProperty("roomId").GetGuid(), Text(full, "roomName")));
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, other, Wednesday, red));
        await AssertRefusedAsync(RoomFull, TryChangeAsync(p.Huda, item, Wednesday, blue));
        await ReadAsync(TryChangeAsync(p.Huda, item, Wednesday));
        await ReadAsync(TryChangeAsync(p.Huda, item, Thursday, blue));
    }

    [Fact]
    public async Task ARoom_IsAnActiveOneOfTheBranch()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        Guid inJeddah = await SchoolWorld.AddRoomAsync(p.World.Omar, Jeddah, "Sea");
        await AssertRefusedAsync(RoomNotOffered, TryPlaceAsync(p.Huda, p.Service, Wednesday, inJeddah));

        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday, blue));
        await SchoolWorld.DeactivateRoomAsync(p.Huda, Riyadh, blue);

        // The place that has it says so, and is still named. It is no longer among those to choose from.
        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal([$"1:{RoomNotOffered}"], ProblemsIn(week));
        Assert.Equal(("Blue", false), (Text(ItemWith(week, 1).GetProperty("room"), "name"), Is(ItemWith(week, 1).GetProperty("room"), "isActive")));
        Assert.Empty(week.GetProperty("rooms").EnumerateArray());
        await AssertRefusedAsync(RoomNotOffered, TryPlaceAsync(p.Huda, p.Service, Thursday, blue));
        await AssertRefusedAsync(RoomNotOffered, TryChangeAsync(p.Huda, item, Thursday, blue));
        await ReadAsync(TryChangeAsync(p.Huda, item, Wednesday));
        Assert.Empty(ProblemsIn(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task WithoutALength_NoDayIsFull_AndTheAnswerSaysSo()
    {
        using Planned p = await PlannedAsync();
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 40));
        for (int i = 0; i < 12; i++)
        {
            await PlaceAsync(p.Huda, p.Service, Wednesday);
        }

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.True(IsNull(HeaderOf(week), "schoolDayMinutes"));
        Assert.Equal((12, 540, false), DayOf(week, p.MohamedId, Wednesday));
        Assert.Empty(ProblemsIn(week));

        await SetLengthAsync(p.Huda, 300);
        Assert.Equal(300, Number(HeaderOf(await ScheduleAsync(p.Huda)), "schoolDayMinutes"));
    }

    [Fact]
    public async Task ADayThatIsOverFullByNow_ShowsIt_StopsTheApproval_AndIsLeftByOnlyOne()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await SetLengthAsync(p.Huda, 60);

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal([$"1:{TeacherFull}", $"2:{TeacherFull}"], ProblemsIn(week));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasProblems, TryApproveWeekAsync(p.Huda, Wednesday, VersionOf(week)));

        // What stays on its day is asked nothing. And out of a full day it always goes.
        JsonElement high = await ReadAsync(TryChangeAsync(p.Huda, ItemWith(week, 1), Wednesday, priority: "High"));
        Assert.Equal(TeacherFull, Text(ItemOfEdit(high), "problem"));
        JsonElement moved = await ReadAsync(TryChangeAsync(p.Huda, ItemWith(week, 1), Thursday, priority: "High"));

        // The one that stayed behind is told of too, because it has no problem any more.
        JsonElement around = Assert.Single(moved.GetProperty("around").EnumerateArray().ToArray());
        Assert.Equal((2, true), (NumberIn(around), IsNull(around, "problem")));
        await ApproveWeekAsync(p.Huda);
    }

    [Fact]
    public async Task TheDaysOfTheNextSession_SayWhyEachCannotBeUsed()
    {
        using Planned p = await PlannedAsync();
        (HttpClient rami, Guid _, JsonElement motor) = await RamiAsync(p);
        using HttpClient ramis = rami;
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await SetLengthAsync(p.Huda, 60);
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);
        await PlaceAsync(p.Huda, p.Service, Today, blue);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);

        JsonElement[] choices = await ListAsync(p.Huda, ScheduleUrl($"/days?week={Wednesday}&studentId={p.World.Student}"));

        Assert.Equal([(Id(motor), 1), (p.Service, 2)], choices.Select(c => (c.GetProperty("sessionServiceId").GetGuid(), NumberIn(c))));
        Assert.Equal(
            [
                (LastSunday, DayPast, null), (Yesterday, DayPast, null), (Today, StudentFull, null), (Wednesday, null, null),
                (Thursday, "iep.sessions.day_off", "إجازة"),
            ],
            RefusalsIn(choices[0]));
        Assert.Equal(
            [
                (LastSunday, DayPast, null), (Yesterday, DayPast, null), (Today, TeacherFull, null), (Wednesday, TeacherAbsent, null),
                (Thursday, "iep.sessions.day_off", "إجازة"),
            ],
            RefusalsIn(choices[1]));
        Assert.Equal([Today], choices[0].GetProperty("days").EnumerateArray()
            .Where(d => d.GetProperty("fullRoomIds").EnumerateArray().Any(r => r.GetGuid() == blue)).Select(d => Text(d, "date")));
    }

    [Fact]
    public async Task TheDaysOfAPlacedSession_LeaveItsOwnDayOpen_AndALockedOneHasNone()
    {
        using Planned p = await PlannedAsync();
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);

        JsonElement choice = Assert.Single(await ListAsync(p.Huda, ScheduleUrl($"/days?week={Wednesday}&sessionId={SessionOf(item)}")));
        Assert.Equal((SessionOf(item), 1), (SessionOf(choice), NumberIn(choice)));
        Assert.Equal([DayPast, DayPast, null, null, null], RefusalsIn(choice).Select(d => d.Code));

        await ReadAsync(TryNotHeldAsync(p.Mohamed, (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech))[0]));
        choice = Assert.Single(await ListAsync(p.Huda, ScheduleUrl($"/days?week={Wednesday}&sessionId={SessionOf(item)}")));
        Assert.All(RefusalsIn(choice), d => Assert.Equal(NotPlanned, d.Code));

        // In a week that is over, for every session.
        choice = Assert.Single(await ListAsync(p.Huda, ScheduleUrl($"/days?week=2030-01-08&studentId={p.World.Student}")));
        Assert.All(RefusalsIn(choice), d => Assert.Equal(WeekOver, d.Code));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, p.Huda.GetAsync(TestApi.Url(ScheduleUrl($"/days?week={NextSunday}&sessionId={SessionOf(item)}"))));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.class_schedule.student_not_found",
            p.Layla.GetAsync(TestApi.Url(ScheduleUrl($"/days?studentId={p.World.Student}", Jeddah))));
        await AssertInvalidAsync(p.Huda.GetAsync(TestApi.Url(ScheduleUrl("/days"))), "sessionId");
        await AssertInvalidAsync(p.Huda.GetAsync(TestApi.Url(ScheduleUrl("/days?week=0001-01-01&studentId=" + p.World.Student))), "week");
    }

    private static (string? Date, string? Code, string? DayOff)[] RefusalsIn(JsonElement choice) =>
    [
        .. choice.GetProperty("days").EnumerateArray().Select(d => IsNull(d, "refusal")
            ? (Text(d, "date"), null, null)
            : (Text(d, "date"), Text(d.GetProperty("refusal"), "code"), Text(d.GetProperty("refusal"), "dayOffName"))),
    ];
}
