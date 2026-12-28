using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 93: what the week says of its students, classes and teachers, the order of a day, and the calendar by month.</summary>
public sealed class ClassScheduleWeekTests(ApiFactory factory) : ClassScheduleTestBase(factory)
{
    /// <summary>On the real date, because the school year of the tests is about that.</summary>
    [Fact]
    public async Task TheStudents_HaveTheirGradeClassAndProgramme_AndTheGradesTheOrderOfTheStructure()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        await Factory.ExecuteAsync("update education.groups set \"ProgramId\" = @program where \"Id\" = @group", ("program", c.School.Program), ("group", c.School.GroupA));
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        (Guid second, _, _) = await CopyForAnotherStudentAsync(w, iep, "1800000002");
        (Guid third, _, _) = await CopyForAnotherStudentAsync(w, iep, "1800000003");
        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Students}/{second}/enrolments",
            new { academicYearId = c.School.Year, gradeId = c.School.G2, groupId = c.School.Group2A }, HttpStatusCode.Created);

        JsonElement week = await ScheduleAsync(w.Huda);

        Assert.Equal(
            (c.School.G1, "1A", c.School.Program),
            (StudentIn(week, w.Student).GetProperty("gradeId").GetGuid(), Text(StudentIn(week, w.Student).GetProperty("class"), "en"),
                StudentIn(week, w.Student).GetProperty("programId").GetGuid()));
        Assert.Equal((c.School.G2, true), (StudentIn(week, second).GetProperty("gradeId").GetGuid(), IsNull(StudentIn(week, second), "programId")));
        Assert.True(IsNull(StudentIn(week, third), "gradeId") && IsNull(StudentIn(week, third), "class"));
        Assert.Equal([c.School.G1, c.School.G2], week.GetProperty("grades").EnumerateArray().Select(Id));
        Assert.Equal(["Inclusion"], week.GetProperty("programs").EnumerateArray().Select(g => Text(g, "nameEn")));

        // The order of the structure, and not that of the names, the ids or the students.
        await Factory.ExecuteAsync("update education.grades set \"Sequence\" = 90 where \"Id\" = @g1", ("g1", c.School.G1));
        Assert.Equal([c.School.G2, c.School.G1], (await ScheduleAsync(w.Huda)).GetProperty("grades").EnumerateArray().Select(Id));
    }

    [Fact]
    public async Task TheWeek_HasItsDays_ItsTeachersWithEachDay_AndTheRoomsToChooseFrom()
    {
        using Planned p = await PlannedAsync();
        (HttpClient Client, Guid Id, JsonElement Service) rami = await RamiAsync(p);
        using HttpClient ramis = rami.Client;
        Guid blue = await RoomAsync(p.Huda, "Blue");
        await SchoolWorld.DeactivateRoomAsync(p.Huda, Riyadh, await RoomAsync(p.Huda, "Attic"));
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Thursday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);

        JsonElement week = await ScheduleAsync(p.Huda);

        Assert.Equal(
            [(LastSunday, true, null, true), (Yesterday, true, null, true), (Today, true, null, false), (Wednesday, true, null, false), (Thursday, true, "إجازة", false)],
            week.GetProperty("days").EnumerateArray().Select(d => (Text(d, "date"), Is(d, "isSchoolDay"), Text(d, "dayOffName"), Is(d, "isPast"))));
        Assert.Equal((2, 90, false), DayOf(week, p.MohamedId, Wednesday));

        // Who gives a service of a student is there with nothing on their days.
        Assert.Equal((0, 0, false), DayOf(week, rami.Id, Wednesday));
        Assert.Equal([blue], week.GetProperty("rooms").EnumerateArray().Select(Id));
        Assert.Equal([p.World.Student], week.GetProperty("students").EnumerateArray().Select(Id));
    }

    [Fact]
    public async Task ADay_IsANumberedList_ByPriorityAndThenByTheOrderThatWasGiven()
    {
        using Planned p = await PlannedAsync();
        await ReadAsync(TryTotalAsync(p.Huda, p.Iep, p.Speech, 10));
        foreach (string priority in new[] { "Low", "Normal", "High", "Normal" })
        {
            await PlaceAsync(p.Huda, p.Service, Wednesday, priority: priority);
        }

        // One that has its day from the IEP stands in the same list, and comes last of its priority.
        await PlanAsync(p.Huda, p.Iep, p.Speech, (5, Wednesday));
        JsonElement week = await ScheduleAsync(p.Huda);
        Assert.Equal("3 2 4 5 1", OrderOf(week, p.MohamedId, Wednesday));

        JsonElement ordered = await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, IdsOf(week, 1, 5, 2, 4, 3)));

        // A priority stays a group, whatever is asked.
        Assert.Equal([3, 5, 2, 4, 1], ordered.GetProperty("around").EnumerateArray().OrderBy(i => Number(i, "position")).Select(NumberIn));
        Assert.Equal("3 5 2 4 1", OrderOf(await ScheduleAsync(p.Huda), p.MohamedId, Wednesday));

        // A new one goes last, a moved one too, and another priority moves nothing but its own place.
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await ReadAsync(TryChangeAsync(p.Huda, ItemWith(week, 5), Thursday));
        await ReadAsync(TryChangeAsync(p.Huda, ItemWith(week, 5), Wednesday));
        Assert.Equal("3 2 4 6 5 1", OrderOf(await ScheduleAsync(p.Huda), p.MohamedId, Wednesday));

        await ApproveWeekAsync(p.Huda);
        Assert.Equal("3 2 4 6 5 1", OrderOf(await ScheduleAsync(p.Huda), p.MohamedId, Wednesday));
    }

    [Fact]
    public async Task AnOrder_NamesExactlyTheSessionsOfTheDay()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        JsonElement week = await PlaceWeekAsync(p, Thursday);
        const string outdated = "iep.class_schedule.order_outdated";

        await AssertRefusedAsync(HttpStatusCode.Conflict, outdated, TryOrderAsync(p.Huda, p.MohamedId, Wednesday, IdsOf(week, 1)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, outdated, TryOrderAsync(p.Huda, p.MohamedId, Wednesday, IdsOf(week, 2, 1, 3)));
        await AssertRefusedAsync(HttpStatusCode.Conflict, outdated, TryOrderAsync(p.Huda, Guid.CreateVersion7(), Wednesday, IdsOf(week, 2, 1)));
        await AssertInvalidAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, IdsOf(week, 1, 1)), "sessionIds");
        await AssertInvalidAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday), "sessionIds");
        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Wednesday, IdsOf(week, 2, 1)));
    }

    [Fact]
    public async Task AStartedSession_KeepsItsNumberInTheDay_AndItsVersion()
    {
        using Planned p = await PlannedAsync();
        foreach (int _ in Enumerable.Range(0, 3))
        {
            await PlaceAsync(p.Huda, p.Service, Today);
        }

        JsonElement week = await ApproveWeekAsync(p.Huda, Today);
        JsonElement started = await ReadAsync(TryStartAsync(p.Mohamed, (await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech))[1]));

        await ReadAsync(TryOrderAsync(p.Huda, p.MohamedId, Today, IdsOf(week, 2, 3, 1)));

        // The others go around it, and who records it is not disturbed.
        Assert.Equal("3 2 1", OrderOf(await ScheduleAsync(p.Huda), p.MohamedId, Today));
        Assert.Equal(Version(started), Version(await ReadSessionAsync(p.Mohamed, started)));
    }

    [Fact]
    public async Task TheMonth_CountsWhatIsInForce_AndSaysWhereEachWeekStands()
    {
        using Planned p = await PlannedAsync();
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", "2030-01-24");
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await ApproveWeekAsync(p.Huda);
        await PlaceAsync(p.Huda, p.Service, NextMonday);

        JsonElement month = await GetAsync(p.Huda, ScheduleUrl("/months/2030-01"));

        JsonElement[] days = [.. month.GetProperty("days").EnumerateArray()];
        Assert.Equal((31, "2030-01-01", "2030-01-31"), (days.Length, Text(days[0], "date"), Text(days[^1], "date")));
        Assert.Equal([(Wednesday, 2)], days.Where(d => Number(d, "sessions") > 0).Select(d => (Text(d, "date"), Number(d, "sessions"))));
        Assert.Equal((false, true, "إجازة"), (Is(days[17], "isSchoolDay"), Is(days[23], "isSchoolDay"), Text(days[23], "dayOffName")));
        Assert.Equal(
            [
                ("2029-12-30", "2030-01-03", "None", true, 0), ("2030-01-06", "2030-01-10", "None", true, 0), (LastSunday, Thursday, "Approved", false, 0),
                (NextSunday, NextThursday, "Draft", false, 1), ("2030-01-27", "2030-01-31", "None", false, 0),
            ],
            month.GetProperty("weeks").EnumerateArray()
                .Select(w => (Text(w, "startDate"), Text(w, "endDate"), Text(w, "state"), Is(w, "isOver"), Number(w, "draftPlaces"))));

        // One that was Not held is no longer counted, and one that was held without a day is.
        JsonElement[] sessions = await SessionsOfAsync(p.Mohamed, p.Iep, p.Speech);
        await ReadAsync(TryNotHeldAsync(p.Mohamed, sessions[0]));
        await ReadAsync(TryStartAsync(p.Mohamed, sessions[3]));
        days = [.. (await GetAsync(p.Layla, ScheduleUrl("/months/2030-01"))).GetProperty("days").EnumerateArray()];
        Assert.Equal([(Today, 1), (Wednesday, 1)], days.Where(d => Number(d, "sessions") > 0).Select(d => (Text(d, "date"), Number(d, "sessions"))));

        await AssertInvalidAsync(p.Huda.GetAsync(TestApi.Url(ScheduleUrl("/months/2030-13"))), "month");
        await AssertInvalidAsync(p.Huda.GetAsync(TestApi.Url(ScheduleUrl("/months/0001-01"))), "month");
    }

    [Fact]
    public async Task TheWeek_AsksTheSameQueries_ForTwoStudentsAndForAHundredAndFifty()
    {
        using Planned p = await PlannedAsync();
        await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Wednesday));
        await PlaceAsync(p.Huda, p.Service, Thursday, await RoomAsync(p.Huda, "Blue"));

        // Once before it counts: the check of her session is cached for a few seconds only.
        await ScheduleAsync(p.Huda);
        using QueryCounter queries = new();
        Assert.Equal(2, (await ScheduleAsync(p.Huda)).GetProperty("students").GetArrayLength());
        int forTwo = queries.Count;

        await CopyForManyAsync(p, 148);
        await ScheduleAsync(p.Huda);
        queries.Reset();
        JsonElement week = await ScheduleAsync(p.Huda);

        Assert.Equal((150, 150), (week.GetProperty("students").GetArrayLength(), ItemsOfWeek(week).Length));
        Assert.Equal(forTwo, queries.Count);
    }

    [Fact]
    public async Task PlanningAWholeWeek_AsksTheSameQueries_ForTwoStudentsAndForAHundredAndFifty()
    {
        using Planned p = await PlannedAsync();

        // Each copy of Salem has this one on Wednesday too.
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Wednesday));
        await CopyForManyAsync(p, 1);
        (int, int, int) forTwo = await QueriesAsync(2);

        await Factory.ExecuteAsync("delete from iep.class_schedule_places; delete from iep.class_schedules");
        await CopyForManyAsync(p, 148, from: 2);

        Assert.Equal(forTwo, await QueriesAsync(150));

        async Task<(int ToPlace, int Copy, int Fill)> QueriesAsync(int students)
        {
            // Once before it counts: the check of her session is cached for a few seconds only.
            await ScheduleAsync(p.Huda);
            using QueryCounter queries = new();
            Assert.Equal(2 * students, (await ToPlaceAsync(p.Huda, NextSunday)).Length);
            int toPlace = queries.Count;
            queries.Reset();
            Assert.Equal((students, students), PlacedIn(await ReadAsync(TryCopyAsync(p.Huda, NextSunday))));
            int copy = queries.Count;
            queries.Reset();
            Assert.Equal((2 * students, 0), PlacedIn(await ReadAsync(TryFillAsync(p.Huda, "2030-02-03"))));
            return (toPlace, copy, queries.Count);
        }
    }

    /// <summary>Salem so many times more, each with his IEP, its service and its sessions.</summary>
    /// <param name="from">Another one than before for more of them.</param>
    private Task CopyForManyAsync(Planned p, int students, int from = 1) => Factory.ExecuteAsync(
        """
        with made as (select n, gen_random_uuid() student, gen_random_uuid() iep, gen_random_uuid() service from generate_series(@from, @from + @students - 1) n),
        copied as (insert into students.students select r.* from made, students.students s,
            jsonb_populate_record(s, jsonb_build_object('Id', made.student::text, 'IdNumber', (1810000000 + made.n)::text, 'StudentNumber', 'RA' || (1810000000 + made.n))) r
            where s."Id" = @student),
        ieps as (insert into iep.ieps select r.* from made, iep.ieps i,
            jsonb_populate_record(i, jsonb_build_object('Id', made.iep::text, 'StudentId', made.student::text)) r where i."Id" = @iep),
        services as (insert into iep.iep_session_services select r.* from made, iep.iep_session_services v,
            jsonb_populate_record(v, jsonb_build_object('Id', made.service::text, 'IepId', made.iep::text)) r where v."IepId" = @iep)
        insert into iep.iep_sessions select r.* from made, iep.iep_sessions s,
            jsonb_populate_record(s, jsonb_build_object('Id', gen_random_uuid()::text, 'SessionServiceId', made.service::text)) r where s."SessionServiceId" = @service
        """,
        ("from", from), ("students", students), ("student", p.World.Student), ("iep", Id(p.Iep)), ("service", p.Service));

    private async Task<JsonElement> PlaceWeekAsync(Planned p, string day)
    {
        await PlaceAsync(p.Huda, p.Service, day);
        return await ScheduleAsync(p.Huda);
    }

    private static Guid[] IdsOf(JsonElement week, params int[] numbers) => [.. numbers.Select(n => SessionOf(ItemWith(week, n)))];
}
