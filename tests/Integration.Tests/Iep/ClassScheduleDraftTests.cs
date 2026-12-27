using System.Net;
using System.Text.Json;
using Integration.Tests.Students;
using Npgsql;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: building the week as a draft. Which session is placed, what is left, and what becomes of a place when its session, its IEP or
/// its student goes another way.</summary>
public sealed class ClassScheduleDraftTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    [Fact]
    public async Task ASupervisorPlacesTheNextSession_AndTheSessionItselfStaysAsItIs()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "الأزرق");
        string sessions = string.Concat((await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Select(s => s.GetRawText()));
        JsonElement none = await ScheduleAsync(p.Huda);
        Assert.Equal(("None", null, LastSunday, Thursday, Today, false),
            (StateOfWeek(none), VersionOf(none), Text(HeaderOf(none), "startDate"), Text(HeaderOf(none), "endDate"), Text(HeaderOf(none), "today"), Is(HeaderOf(none), "isOver")));
        Assert.Equal("SPEECH:2", LeftOf(StudentIn(none, p.World.Student)));

        JsonElement first = await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement second = await PlaceAsync(p.Huda, p.Service, Thursday, blue, "High");

        JsonElement item = ItemOfEdit(first);
        Assert.Equal((1, Wednesday, "Planned", "Normal", 1, 45), (NumberIn(item), Text(item, "day"), Text(item, "status"), Text(item, "priority"), Number(item, "position"), Number(item, "minutes")));
        Assert.True(Is(item, "isDraft") && Is(item, "canChange") && Is(item, "canRemove") && IsNull(item, "room") && IsNull(item, "problem"));
        Assert.Equal(("Draft", "SPEECH:1"), (StateOfWeek(first), LeftOf(first.GetProperty("student"))));
        item = ItemOfEdit(second);
        Assert.Equal((2, blue, "الأزرق", "High"), (NumberIn(item), Id(item.GetProperty("room")), Text(item.GetProperty("room"), "name"), Text(item, "priority")));
        Assert.Equal("SPEECH:0", LeftOf(second.GetProperty("student")));
        Assert.Equal((1, 45, false), DayOf(second, p.MohamedId, Thursday));

        // What the answer said is what the week has.
        JsonElement week = await ScheduleAsync(p.Layla, Thursday);
        Assert.Equal($"1@{Wednesday}* 2@{Thursday}*", LineOf(week));
        Assert.Equal(VersionOf(second), VersionOf(week));
        Assert.Equal(Version(item), Version(ItemWith(week, 2)));
        Assert.Equal(sessions, string.Concat((await SessionsOfAsync(p.Huda, p.Iep, p.Speech)).Select(s => s.GetRawText())));
    }

    [Fact]
    public async Task MoreThanIsLeft_CanBePlaced_UntilNoSessionIsWithoutADay()
    {
        using Planned p = await PlannedAsync();
        foreach (string day in new[] { Wednesday, Thursday, Wednesday, Thursday })
        {
            await PlaceAsync(p.Huda, p.Service, day);
        }

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal($"1@{Wednesday}* 2@{Thursday}* 3@{Wednesday}* 4@{Thursday}*", LineOf(week));
        JsonElement service = Assert.Single(StudentIn(week, p.World.Student).GetProperty("services").EnumerateArray().ToArray());
        Assert.Equal((0, false), (Number(service, "left"), Is(service, "hasNext")));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.class_schedule.nothing_left", TryPlaceAsync(p.Huda, p.Service, Today));

        // The other week has its own count, but no session for it.
        Assert.Equal("SPEECH:0", LeftOf(StudentIn(await ScheduleAsync(p.Huda, NextSunday), p.World.Student)));
    }

    [Fact]
    public async Task WhatIsLeft_CountsThisWeekOnly_AndNotEverySessionWithoutADay()
    {
        using Planned p = await PlannedAsync();
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 30));
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        Assert.Equal("SPEECH:1", LeftOf(StudentIn(await ScheduleAsync(p.Huda), p.World.Student)));
        Assert.Equal("SPEECH:2", LeftOf(StudentIn(await ScheduleAsync(p.Huda, NextSunday), p.World.Student)));

        // One that was Not held on its day is one of the week too. And a service that has ended has none left.
        await PlanAsync(p.Huda, p.Iep, p.Speech, (2, Thursday));
        await ReadAsync(TryNotHeldAsync(p.Mohamed, (await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[1]));
        Assert.Equal("SPEECH:0", LeftOf(StudentIn(await ScheduleAsync(p.Huda), p.World.Student)));
        await ReadAsync(TryPostAsync(p.Huda, p.Iep, UrlOf(p.Speech, "/end"), new { endDate = Today }));
        Assert.Equal("SPEECH:0", LeftOf(StudentIn(await ScheduleAsync(p.Huda, NextSunday), p.World.Student)));
    }

    [Fact]
    public async Task OnlyASessionOfAnActiveIep_IsPlaced_AlsoInItsGracePeriod()
    {
        using Planned p = await PlannedAsync();
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found", TryPlaceAsync(p.Huda, Guid.CreateVersion7(), Wednesday));
        await AssertInvalidAsync(TryPlaceAsync(p.Huda, p.Service, null), "day");
        await AssertInvalidAsync(TryPlaceAsync(p.Huda, p.Service, Wednesday, priority: "Urgent"), "priority");

        // The IEP ends on 28 January, and its grace period on 4 February.
        await PlaceAsync(p.Huda, p.Service, "2030-02-04");
        Assert.Equal("1@2030-02-04*", LineOf(await ScheduleAsync(p.Huda, "2030-02-04")));

        JsonElement next = await PrepareNextAsync(p.Huda, p.Iep);
        await AssertRefusedAsync(
            HttpStatusCode.Conflict, "iep.sessions.active_only", TryPlaceAsync(p.Huda, Id(SessionServices(next)[0]), Wednesday));
        await ReadAsync(TryCancelIepAsync(p.Huda, p.Iep));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotOpenIep, TryPlaceAsync(p.Huda, p.Service, Wednesday));
    }

    [Fact]
    public async Task ThereIsOneForEachBranchAndWeek_WhicheverDayNamesIt()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Today);
        uint? version = VersionOf(await PlaceAsync(p.Layla, p.Service, Thursday));

        // The weekend belongs to the week that comes.
        foreach (string day in new[] { "2030-01-11", LastSunday, Wednesday, Thursday })
        {
            JsonElement week = await ScheduleAsync(p.Huda, day);
            Assert.Equal((LastSunday, version), (Text(HeaderOf(week), "startDate"), VersionOf(week)));
        }

        foreach (string day in new[] { "2030-01-18", NextSunday })
        {
            JsonElement next = await ScheduleAsync(p.Huda, day);
            Assert.Equal((NextSunday, "None"), (Text(HeaderOf(next), "startDate"), StateOfWeek(next)));
        }

        Assert.Equal("None", StateOfWeek(await ScheduleAsync(p.Layla, branch: Jeddah)));
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            """
            insert into iep.class_schedules select r.* from iep.class_schedules s, jsonb_populate_record(s, jsonb_build_object('Id', gen_random_uuid()::text)) r
            """));
        Assert.Equal("ux_class_schedules_week", refused.ConstraintName);
    }

    [Fact]
    public async Task OtherSchoolDays_DoNotLoseTheWeekThatWasMadeBefore()
    {
        using Planned p = await PlannedAsync();
        uint? version = VersionOf(await PlaceAsync(p.Huda, p.Service, NextMonday));

        await SchoolWorld.SetSchoolDaysAsync(p.Huda, Riyadh, "saturday", "sunday", "monday", "tuesday");

        JsonElement week = await ScheduleAsync(p.Huda, NextMonday);
        Assert.Equal(("2030-01-19", "Draft", version, $"1@{NextMonday}*"), (Text(HeaderOf(week), "startDate"), StateOfWeek(week), VersionOf(week), LineOf(week)));
        await PlaceAsync(p.Huda, p.Service, "2030-01-19");
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.class_schedules"));
    }

    [Fact]
    public async Task APlace_IsChangedAndTakenOut_OverTheVersionThatTheCallerSaw()
    {
        using Planned p = await PlannedAsync();
        Guid blue = await RoomAsync(p.Huda, "Blue");
        JsonElement placed = await PlaceAsync(p.Huda, p.Service, Wednesday);

        JsonElement changed = await ReadAsync(TryChangeAsync(p.Huda, ItemOfEdit(placed), Thursday, blue, "Low", Version(ItemOfEdit(placed))));

        JsonElement item = ItemOfEdit(changed);
        Assert.Equal((Thursday, blue, "Low", true), (Text(item, "day"), Id(item.GetProperty("room")), Text(item, "priority"), Is(item, "isDraft")));
        Assert.NotEqual(VersionOf(placed), VersionOf(changed));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryChangeAsync(p.Layla, item, Wednesday, version: Version(ItemOfEdit(placed))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryTakeOutAsync(p.Layla, item, Version(ItemOfEdit(placed))));

        // The same once more is no change.
        Assert.Equal(VersionOf(changed), VersionOf(await ReadAsync(TryChangeAsync(p.Layla, item, Thursday, blue, "Low", Version(item)))));

        // Only within the week, and only what stands in it.
        await AssertRefusedAsync("iep.class_schedule.day_in_another_week", TryChangeAsync(p.Huda, item, NextSunday));
        JsonElement unplaced = JsonSerializer.SerializeToElement(new { sessionId = Id((await SessionsOfAsync(p.Huda, p.Iep, p.Speech))[2]) });
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, TryChangeAsync(p.Huda, unplaced, Wednesday));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, TryTakeOutAsync(p.Huda, unplaced));
        await AssertInvalidAsync(TryChangeAsync(p.Huda, item, Thursday, priority: null), "priority");

        JsonElement gone = await ReadAsync(TryTakeOutAsync(p.Layla, item, Version(item)));
        Assert.True(IsNull(gone, "item"));
        Assert.Equal("SPEECH:2", LeftOf(gone.GetProperty("student")));
        Assert.NotEqual(VersionOf(changed), VersionOf(gone));
        Assert.Equal(("Draft", string.Empty), (StateOfWeek(gone), LineOf(await ScheduleAsync(p.Huda))));

        // Its session is the next one again.
        Assert.Equal(1, NumberIn(ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday))));
    }

    [Fact]
    public async Task ASessionThatWasStarted_KeepsItsPlaceWithTheProblem_UntilTheSupervisorTakesItOut()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement session = (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech))[0];
        await ReadAsync(TryStartAsync(p.Mohamed, session));

        JsonElement week = await ScheduleAsync(p.Huda);
        JsonElement item = Assert.Single(ItemsOfWeek(week));
        Assert.Equal(("Draft", Wednesday, true, false, true), (Text(item, "status"), Text(item, "day"), Is(item, "isDraft"), Is(item, "canChange"), Is(item, "canRemove")));
        Assert.Equal([$"1:{NotPlanned}"], ProblemsIn(week));

        // It takes its minutes on the day on which it was held.
        Assert.Equal(((1, 45, false), (0, 0, false)), (DayOf(week, p.MohamedId, Today), DayOf(week, p.MohamedId, Wednesday)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryChangeAsync(p.Huda, item, Thursday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, HasProblems, TryApproveWeekAsync(p.Huda, Wednesday, VersionOf(week)));

        // When the start is undone, the place holds again.
        await ReadAsync(TryUndoAsync(p.Mohamed, session));
        Assert.Empty(ProblemsIn(await ScheduleAsync(p.Huda)));
        await ReadAsync(TryStartAsync(p.Mohamed, session));

        // Without the place it stands on its held date, and nobody moves it from there.
        JsonElement held = ItemOfEdit(await ReadAsync(TryTakeOutAsync(p.Huda, item)));
        Assert.Equal((Today, false, false, false), (Text(held, "day"), Is(held, "isDraft"), Is(held, "canChange"), Is(held, "canRemove")));
        week = await ScheduleAsync(p.Huda);
        Assert.Equal(($"1@{Today}", "SPEECH:1"), (LineOf(week), LeftOf(StudentIn(week, p.World.Student))));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryChangeAsync(p.Huda, held, Thursday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, NotPlanned, TryTakeOutAsync(p.Huda, held));
    }

    [Fact]
    public async Task ASessionThatWasNotHeld_IsTakenOutOfTheDraftToo_AndTakesNoMinutes()
    {
        using Planned p = await PlannedAsync();
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        await ReadAsync(TryNotHeldAsync(p.Mohamed, (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech))[0]));

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal([$"1:{NotPlanned}"], ProblemsIn(week));
        Assert.Equal((0, 0, false), DayOf(week, p.MohamedId, Wednesday));

        await ReadAsync(TryTakeOutAsync(p.Huda, item));
        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(p.Huda)));
    }

    [Fact]
    public async Task FewerSessions_TakeThoseWithoutAPlaceFirst_AndAPlaceGoesWithItsSession()
    {
        using Planned p = await PlannedAsync();
        JsonElement first = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        Guid second = SessionOf(ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Thursday)));
        await ReadAsync(TryTakeOutAsync(p.Huda, first));

        // Number 2 has the only place, so 1, 3 and 4 go before it. It is number 1 then.
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 1));
        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal(($"1@{Thursday}*", second), (LineOf(week), SessionOf(Assert.Single(ItemsOfWeek(week)))));

        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 2));
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 1));
        Assert.Equal($"1@{Thursday}*", LineOf(await ScheduleAsync(p.Huda)));
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from iep.class_schedule_places"));
    }

    [Fact]
    public async Task AnotherProviderAndAnotherLength_CountForThePlaceAtOnce()
    {
        using Planned p = await PlannedAsync();
        (HttpClient rami, Guid ramiId, JsonElement _) = await RamiAsync(p);
        using HttpClient ramis = rami;
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, ramiId, Wednesday);
        Assert.Empty(ProblemsIn(await ScheduleAsync(p.Huda)));

        await ReadAsync(TryPutAsync(p.Huda, p.Iep, UrlOf(p.Speech, "/provider"), new { providerId = ramiId }));

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal(ramiId, Assert.Single(ItemsOfWeek(week)).GetProperty("teacherId").GetGuid());
        Assert.Equal([$"1:{TeacherAbsent}"], ProblemsIn(week));

        await SetLengthAsync(p.Huda, 50);
        JsonElement item = ItemOfEdit(await ReadAsync(TryChangeAsync(p.Huda, ItemWith(week, 1), Thursday)));
        Assert.True(IsNull(item, "problem"));
        await ReadAsync(TryPutAsync(p.Huda, p.Iep, UrlOf(p.Speech), Session(Id(p.Speech.GetProperty("service")), null, "Individual", 2, 60)));
        week = await ScheduleAsync(p.Huda);
        Assert.Equal(60, Number(ItemWith(week, 1), "minutes"));
        Assert.Equal([$"1:{TeacherFull}"], ProblemsIn(week));
    }

    [Fact]
    public async Task WhenTheIepEnds_ItsPlacesCountNowhere_AndComeBackWithIt_UntilTheWeekIsApproved()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await ReadAsync(TryCancelIepAsync(p.Huda, p.Iep));

        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal(("Draft", string.Empty), (StateOfWeek(week), LineOf(week)));
        Assert.Empty(week.GetProperty("students").EnumerateArray());

        await ReadAsync(TryReopenAsync(p.Huda, p.Iep, End));
        Assert.Equal($"1@{Wednesday}*", LineOf(await ScheduleAsync(p.Huda)));

        await ReadAsync(TryCancelIepAsync(p.Huda, p.Iep));
        Assert.Equal("Approved", StateOfWeek(await ApproveWeekAsync(p.Huda)));
        await ReadAsync(TryReopenAsync(p.Huda, p.Iep, End));
        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(p.Huda)));
        Assert.Equal("1 2 3 4", await LineOfAsync(p.Huda, p.Iep, p.Speech));
    }

    [Fact]
    public async Task WhenTheStudentMoves_TheOldBranchHasNoPlaceOfThemAnyMore_AndTheNewOnePlansAnew()
    {
        using Planned p = await PlannedAsync();
        JsonElement item = ItemOfEdit(await PlaceAsync(p.Huda, p.Service, Wednesday));
        await MoveBranchAsync(p.World);

        JsonElement old = await ScheduleAsync(p.Huda);
        Assert.Equal(string.Empty, LineOf(old));
        Assert.Empty(old.GetProperty("students").EnumerateArray());
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, TryTakeOutAsync(p.Huda, item));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found", TryPlaceAsync(p.Huda, p.Service, Wednesday));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found", TryPlaceAsync(p.Layla, p.Service, Wednesday));

        Assert.Equal("SPEECH:2", LeftOf(StudentIn(await ScheduleAsync(p.World.Omar, branch: Jeddah), p.World.Student)));
        JsonElement placed = await ReadAsync(TryPlaceAsync(p.World.Omar, p.Service, Thursday, branch: Jeddah));
        Assert.Equal((1, Thursday), (NumberIn(ItemOfEdit(placed)), Text(ItemOfEdit(placed), "day")));

        // The approval in Riyadh takes nothing of Jeddah.
        await ApproveWeekAsync(p.Huda);
        Assert.Equal($"1@{Thursday}*", LineOf(await ScheduleAsync(p.World.Omar, branch: Jeddah)));
    }

    [Fact]
    public async Task APlaceInAWeekThatIsOver_HoldsItsSessionNoLonger()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        MoveToDate(NextSunday, 8);
        using HttpClient huda = await LaterAsync("huda");
        Assert.Equal($"1@{Wednesday}*", LineOf(await ScheduleAsync(huda, Wednesday)));

        // Nobody can take it out of there any more, so it is the next one again.
        Assert.Equal(1, NumberIn(ItemOfEdit(await PlaceAsync(huda, p.Service, NextMonday))));

        Assert.Equal(string.Empty, LineOf(await ScheduleAsync(huda, Wednesday)));
        Assert.Equal($"1@{NextMonday}*", LineOf(await ScheduleAsync(huda)));
    }
}
