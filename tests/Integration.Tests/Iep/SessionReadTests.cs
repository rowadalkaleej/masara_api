using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 88: the week of an IEP, its sessions without a day, the caller's own ones, and who reads them.</summary>
public sealed class SessionReadTests(ApiFactory factory) : SessionTestBase(factory)
{
    private const string Mine = "/api/v1/iep/sessions/mine";

    [Fact]
    public async Task TheWeek_HasItsDaysWithTheirSessions_AndHowManyEachServiceHas()
    {
        using SectionWorld w = await TuesdayAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await ActiveAsync(w);
        iep = await AddSessionAsync(w.Huda, iep, Session(await ServiceAsync(w, "MOTOR"), ramiId));
        (JsonElement speech, JsonElement motor) = (SessionServices(iep)[0], SessionServices(iep)[1]);
        await PlanAsync(w.Huda, iep, speech, (3, Wednesday), (1, Wednesday), (2, NextSunday));
        await PlanAsync(w.Huda, iep, motor, (4, Wednesday));
        await SchoolWorld.AddDayOffAsync(w.Huda, Riyadh, "إجازة", Wednesday);

        JsonElement week = await WeekAsync(w.Mohamed, iep);

        Assert.Equal(("2030-01-13", Thursday), (Text(week, "startDate"), Text(week, "endDate")));
        JsonElement[] days = [.. week.GetProperty("days").EnumerateArray()];
        Assert.Equal(["2030-01-13", "2030-01-14", Today, Wednesday, Thursday], days.Select(d => Text(d, "date")));
        Assert.All(days, d => Assert.True(Is(d, "isSchoolDay")));
        Assert.Equal([null, null, null, "إجازة", null], days.Select(d => Text(d, "dayOffName")));

        // By the name of the service, and then by number. Those of a colleague are there too.
        Assert.Equal([("Entry MOTOR", 4, false), ("Entry SPEECH", 1, true), ("Entry SPEECH", 3, true)],
            OnDays(week).Select(s => (Text(s.Session.GetProperty("service"), "nameEn"), NumberIn(s.Session), Is(s.Session, "isMine"))));
        Assert.All(OnDays(week), s => Assert.Equal(Wednesday, s.Date));
        Assert.Equal([(Id(speech), 4, (4, 3, 1)), (Id(motor), 4, (4, 1, 3))],
            ServicesIn(week).Select(s => (Id(s), Number(s, "total") ?? 0, CountsOf(s))));
        Assert.Equal([2], OnDays(await WeekAsync(w.Mohamed, iep, NextSunday)).Select(s => NumberIn(s.Session)));
    }

    [Theory]
    [InlineData(null, "2030-01-13")]
    [InlineData("2029-01-01", "2030-01-13")] // before the start: the first week
    [InlineData("2030-01-17", "2030-01-13")]
    [InlineData("2030-01-18", "2030-01-20")] // Friday: the week that comes
    [InlineData("2030-01-24", "2030-01-20")]
    [InlineData("2035-01-01", "2030-02-03")] // after the end: the week of the last day of the grace period
    [InlineData("9999-12-31", "2030-02-03")]
    [InlineData("0001-01-01", "2030-01-13")]
    public async Task AnyDay_GivesTheSchoolWeekThatHoldsIt(string? day, string start)
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);

        Assert.Equal(start, Text(await WeekAsync(w.Huda, iep, day), "startDate"));
    }

    [Fact]
    public async Task AnIepWithoutAnEndInSight_HasALastWeekToo()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w, "9999-12-31", sessionsPerWeek: 1);

        Assert.Equal(10_000, CountsOf(ServicesIn(await WeekAsync(w.Huda, iep, "9999-12-31"))[0]).All);
    }

    [Fact]
    public async Task ADayThatIsNoSchoolDayAnyMore_StillShowsItsSessions()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        await PlanAsync(w.Huda, iep, Assert.Single(SessionServices(iep)), (1, Thursday));

        await SchoolWorld.SetSchoolDaysAsync(w.Huda, Riyadh, "sunday", "monday", "tuesday", "wednesday");

        // Thursday is in the break before the next week now, and only because it has a session.
        Assert.Equal(["2030-01-13", "2030-01-14", Today, Wednesday], Dates(await WeekAsync(w.Huda, iep)));
        JsonElement next = await WeekAsync(w.Huda, iep, Thursday);
        Assert.Equal([Thursday, NextSunday, "2030-01-21", "2030-01-22", "2030-01-23"], Dates(next));
        Assert.Equal((NextSunday, false), (Text(next, "startDate"), Is(next.GetProperty("days")[0], "isSchoolDay")));
        Assert.Equal(1, NumberIn(Assert.Single(OnDays(next)).Session));

        static IEnumerable<string?> Dates(JsonElement week) => week.GetProperty("days").EnumerateArray().Select(d => Text(d, "date"));
    }

    [Fact]
    public async Task ThoseWithoutADay_ComeInPagesByService()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 45));
        await PlanAsync(w.Huda, iep, service, (2, Wednesday));

        JsonElement first = await GetAsync(w.Mohamed, UndatedUrl(iep, service, string.Empty));
        JsonElement last = await GetAsync(w.Mohamed, UndatedUrl(iep, service, "?page=3&pageSize=20"));

        Assert.Equal((44, 20), (Number(first, "totalCount"), first.GetProperty("items").GetArrayLength()));
        Assert.Equal([1, 3, 4], first.GetProperty("items").EnumerateArray().Take(3).Select(NumberIn));
        Assert.Equal([42, 43, 44, 45], last.GetProperty("items").EnumerateArray().Select(NumberIn));
        Assert.Empty(await ItemsAsync(w.Mohamed, UndatedUrl(iep, service, "?page=9")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.services.not_found",
            w.Mohamed.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/session-services/{Guid.CreateVersion7()}/sessions/undated")));
    }

    [Fact]
    public async Task ADraft_HasNoWeek_NoSession_AndNoNumber()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        JsonElement week = await WeekAsync(w.Huda, iep);

        Assert.True(IsNull(week, "startDate") && IsNull(week, "endDate"));
        Assert.Empty(week.GetProperty("days").EnumerateArray());
        Assert.Empty(ServicesIn(week));
        Assert.False(Is(week, "canSetDays"));
        Assert.Empty(await ItemsAsync(w.Huda, UndatedUrl(iep, Assert.Single(SessionServices(iep)))));
        Assert.Empty(await ItemsAsync(w.Mohamed, Mine));
    }

    [Fact]
    public async Task WhoReadsTheIep_ReadsItsSessions_AndNobodyElse_NotTheTeacherOfTheGroupNorTheGuardian()
    {
        using SectionWorld w = await SectionWorldAsync();
        using ClassWorld c = await ClassWorldAsync(w);
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient outsider = await StaffAsync(w.Ahmed, "outsider", Specialist, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        JsonElement service = Assert.Single(SessionServices(iep));
        Guid session = Id((await ItemsAsync(w.Huda, UndatedUrl(iep, service)))[0]);

        foreach (HttpClient reader in new[] { w.Huda, w.Layla, w.Mohamed, sara, coordinator, w.Ahmed })
        {
            Assert.Equal(58, CountsOf(Assert.Single(ServicesIn(await WeekAsync(reader, iep)))).All);
            Assert.Equal(58, (await ItemsAsync(reader, UndatedUrl(iep, service))).Length);
        }

        foreach (HttpClient stranger in new[] { w.Omar, outsider, c.Noura, guardian })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, stranger.GetAsync(TestApi.Url(SessionsUrl(iep))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, stranger.GetAsync(TestApi.Url(UndatedUrl(iep, service))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound,
                SendVersionedAsync(stranger, HttpMethod.Put, PlannedDateUrl(session), new { plannedDate = InDays(1) }, null));
            Assert.Empty(await ItemsAsync(stranger, Mine));
        }
    }

    [Fact]
    public async Task TheWeek_AsksTheSameQueries_HoweverManySessionsThereAre()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday));
        await WeekAsync(w.Huda, iep);
        using QueryCounter queries = new();
        await WeekAsync(w.Huda, iep);
        int forOne = queries.Count;
        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 600));
        await Factory.ExecuteAsync("update iep.iep_sessions set \"PlannedDate\" = @day where \"Number\" <= 200", ("day", new DateOnly(2030, 1, 16)));

        // Once before it counts: the check of her session is cached for a few seconds only.
        await WeekAsync(w.Huda, iep);
        queries.Reset();
        JsonElement week = await WeekAsync(w.Huda, iep);

        Assert.Equal((200, (600, 200, 400)), (OnDays(week).Length, CountsOf(ServicesIn(week)[0])));
        Assert.Equal(forOne, queries.Count);
    }

    [Fact]
    public async Task MyOwn_AreTheCallersSessions_WithWhatComesFirst_AndNoMoreThanTwentyOfAStudent()
    {
        using SectionWorld w = await TuesdayAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await ActiveAsync(w);
        iep = await AddSessionAsync(w.Huda, iep, Session(await ServiceAsync(w, "MOTOR"), ramiId));
        JsonElement service = SessionServices(iep)[0];
        await PlanAsync(w.Huda, iep, service, (2, Thursday), (3, Wednesday));

        // Number 1 is of yesterday and still Planned, and number 4 too, but it was held.
        await SetDaysAsync("2030-01-14", 1, 1);
        await SetDaysAsync("2030-01-14", 4, 4);
        await SetSessionStatusAsync(service, 4, "Complete");

        JsonElement mine = Assert.Single(await ItemsAsync(w.Mohamed, Mine));

        Assert.Equal((w.Student, Id(iep)), (Id(mine.GetProperty("student")), mine.GetProperty("iepId").GetGuid()));
        Assert.Equal((4, 0, 3), (Number(mine, "sessions"), Number(mine, "withoutDay"), Number(mine, "withDay")));
        Assert.Equal([3, 2, 1], mine.GetProperty("next").EnumerateArray().Select(NumberIn));
        Assert.All(mine.GetProperty("next").EnumerateArray(), s => Assert.True(Is(s, "isMine")));
        Assert.Equal((4, 4, 0), Counted(Assert.Single(await ItemsAsync(rami, Mine))));

        // The one of yesterday does not take the place of what comes.
        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 30));
        await SetDaysAsync(Wednesday, 5, 25);
        mine = Assert.Single(await ItemsAsync(w.Mohamed, Mine));
        Assert.Equal((30, 5, 24), Counted(mine));
        JsonElement[] next = [.. mine.GetProperty("next").EnumerateArray()];
        Assert.Equal(20, next.Length);
        Assert.All(next, s => Assert.Equal(Wednesday, Text(s, "plannedDate")));

        // A Supervisor has none by being one, and who left the care team has none any more.
        Assert.Empty(await ItemsAsync(w.Huda, Mine));
        await RemoveMemberAsync(w.Huda, w.Student, w.MohamedId);
        Assert.Empty(await ItemsAsync(w.Mohamed, Mine));

        static (int?, int?, int?) Counted(JsonElement of) => (Number(of, "sessions"), Number(of, "withoutDay"), Number(of, "withDay"));

        Task SetDaysAsync(string day, int from, int to) => Factory.ExecuteAsync(
            "update iep.iep_sessions set \"PlannedDate\" = @day where \"SessionServiceId\" = @service and \"Number\" between @from and @to",
            ("day", DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture)), ("service", Id(service)), ("from", from), ("to", to));
    }

    [Fact]
    public async Task MyOwn_ComeInPagesByStudent_WithTheSameQueriesForAnyNumberOfThem()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        await PlanAsync(w.Huda, iep, Assert.Single(SessionServices(iep)), (1, Wednesday));
        await ItemsAsync(w.Mohamed, Mine);
        using QueryCounter queries = new();
        Assert.Single(await ItemsAsync(w.Mohamed, Mine));
        int forOne = queries.Count;
        foreach (string idNumber in new[] { "1800000002", "1800000003" })
        {
            await CopyForAnotherStudentAsync(w, iep, idNumber);
        }

        // Once before it counts: the check of his session is cached for a few seconds only.
        await ItemsAsync(w.Mohamed, Mine);
        queries.Reset();
        JsonElement[] all = await ItemsAsync(w.Mohamed, Mine);
        Assert.Equal(forOne, queries.Count);
        Assert.Equal([1, 1, 1], all.Select(s => s.GetProperty("next").GetArrayLength()));

        JsonElement second = await GetAsync(w.Mohamed, $"{Mine}?page=2&pageSize=2");
        Assert.Equal(3, Number(second, "totalCount"));
        Assert.Equal(Id(all[2].GetProperty("student")), Id(Assert.Single(second.GetProperty("items").EnumerateArray().ToArray()).GetProperty("student")));
    }

    /// <summary>Another student of Mohamed's with a copy of the IEP, its service and its sessions. A second way through the diagnosis would tell the test
    /// nothing.</summary>
    private async Task CopyForAnotherStudentAsync(SectionWorld w, JsonElement iep, string idNumber)
    {
        Guid student = await RegisterAsync(w.Ahmed, Riyadh, idNumber);
        await AddAsync(w.Huda, student, new { diagnosisId = w.World.Catalog.Autism });
        await AddMemberAsync(w.Huda, student, w.MohamedId);
        (Guid copy, Guid service) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Factory.ExecuteAsync(
            """
            insert into iep.ieps select r.* from iep.ieps i, jsonb_populate_record(i, jsonb_build_object('Id', @copy::text, 'StudentId', @student::text)) r
                where i."Id" = @iep;
            insert into iep.iep_session_services select r.* from iep.iep_session_services v,
                jsonb_populate_record(v, jsonb_build_object('Id', @service::text, 'IepId', @copy::text)) r where v."IepId" = @iep;
            insert into iep.iep_sessions select r.* from iep.iep_sessions s join iep.iep_session_services v on v."Id" = s."SessionServiceId",
                jsonb_populate_record(s, jsonb_build_object('Id', gen_random_uuid()::text, 'SessionServiceId', @service::text)) r where v."IepId" = @iep;
            """,
            ("copy", copy), ("student", student), ("service", service), ("iep", Id(iep)));
    }
}
