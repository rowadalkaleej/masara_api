using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 88: the day of a session, who sets it, and which days it can be.</summary>
public sealed class PlannedDateTests(ApiFactory factory) : SessionTestBase(factory)
{
    [Fact]
    public async Task ASupervisorSetsChangesAndClearsTheDay_WithoutAnEditOfTheIep()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        JsonElement session = (await SessionsOfAsync(w.Huda, iep, service))[1];
        await DrainOutboxAsync();
        string before = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        int told = (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length;
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        JsonElement planned = await ReadAsync(TryPlanAsync(w.Huda, session, Wednesday, Version(session)));

        Assert.Equal((Id(session), Wednesday, "Planned", 45), (Id(planned), Text(planned, "plannedDate"), Text(planned, "status"), Number(planned, "minutes")));
        Assert.NotEqual(Version(session), Version(planned));
        Assert.Equal([(Wednesday, Id(session))], OnDays(await WeekAsync(w.Mohamed, iep)).Select(s => (s.Date, Id(s.Session))));

        // Over the version of before it is refused, and the same day once more is no change.
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryPlanAsync(w.Layla, session, Thursday, Version(session)));
        Assert.Equal(Version(planned), Version(await ReadAsync(TryPlanAsync(w.Layla, session, Wednesday))));
        planned = await ReadAsync(TryPlanAsync(w.Layla, session, Thursday, Version(planned)));
        planned = await ReadAsync(TryPlanAsync(w.Huda, session, null, Version(planned)));
        Assert.True(IsNull(planned, "plannedDate"));

        JsonElement[] history = await HistoryAsync(w.Mohamed, iep);
        Assert.Equal(lines + 3, history.Length);
        Assert.Equal([("PlannedDateChanged", "huda"), ("PlannedDateChanged", "layla"), ("PlannedDateChanged", "huda")],
            history.Take(3).Select(h => (Text(h, "kind"), NameOf(h.GetProperty("by")))));
        Assert.Equal(
            [("plannedDate", Thursday, null), ("plannedDate", Wednesday, Thursday), ("plannedDate", null, Wednesday)], history.Take(3).SelectMany(ChangesOf));
        string of = Text(history[0].GetProperty("changes")[0].GetProperty("of"), "en")!;
        Assert.True(of.StartsWith("Entry SPEECH (", StringComparison.Ordinal) && of.EndsWith("), 2", StringComparison.Ordinal), of);

        // The IEP has the version that it had, and nobody is told.
        await DrainOutboxAsync();
        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
        Assert.Equal(told, (await ToldAsync(w.Mohamed, ServiceEditedKey)).Length);
    }

    [Fact]
    public async Task WhoOnlyReads_IsRefused_AlsoForASessionOfTheirOwn_AndForTheOthersThereIsNone()
    {
        using SectionWorld w = await TuesdayAsync();
        using HttpClient sara = await SaraAsync();
        using HttpClient coordinator = await StaffAsync(w.Ahmed, "coordinator", AcademicCoordinator, Riyadh);
        using HttpClient outsider = await StaffAsync(w.Ahmed, "outsider", Specialist, Riyadh);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement iep = await ActiveAsync(w);
        JsonElement session = (await SessionsOfAsync(w.Mohamed, iep, Assert.Single(SessionServices(iep))))[0];
        Assert.True(Is(session, "isMine"));

        foreach (string? day in new[] { Wednesday, null })
        {
            foreach (HttpClient reader in new[] { w.Mohamed, sara, coordinator, w.Ahmed })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPlanAsync(reader, session, day));
            }

            foreach (HttpClient stranger in new[] { w.Omar, outsider, guardian })
            {
                await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryPlanAsync(stranger, session, day));
            }
        }

        Assert.Equal(HttpStatusCode.NotFound, (await SendVersionedAsync(
            w.Huda, HttpMethod.Put, PlannedDateUrl(Guid.CreateVersion7()), new { plannedDate = Wednesday }, null)).StatusCode);
        Assert.False(Is(await WeekAsync(w.Mohamed, iep), "canSetDays"));
        Assert.True(Is(await WeekAsync(w.Huda, iep), "canSetDays"));
        Assert.Empty(OnDays(await WeekAsync(w.Huda, iep)));
        await ReadAsync(TryPlanAsync(w.Layla, session, Wednesday));
    }

    [Fact]
    public async Task ADay_IsASchoolDayWithinTheIep_AndEachRefusalSaysWhy()
    {
        // 01:00 in Riyadh, when it is still the 14th in UTC.
        MoveToDate(Today, 1);
        using SectionWorld w = await SectionWorldAsync();
        await SchoolWorld.AddDayOffAsync(w.Huda, Riyadh, "إجازة", "2030-01-22", "2030-01-23");
        JsonElement iep = await ActiveAsync(w);
        JsonElement session = (await SessionsOfAsync(w.Huda, iep, Assert.Single(SessionServices(iep))))[0];

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.day_past", TryPlanAsync(w.Huda, session, "2030-01-14"));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.no_school_day", TryPlanAsync(w.Huda, session, "2030-01-18"));
        JsonElement off = await ReadAsync(TryPlanAsync(w.Huda, session, "2030-01-23"), HttpStatusCode.BadRequest);
        Assert.Equal(("iep.sessions.day_off", "إجازة"), (Text(off, "code"), Text(off, "dayOffName")));
        JsonElement after = await ReadAsync(TryPlanAsync(w.Huda, session, "2030-02-05"), HttpStatusCode.BadRequest);
        Assert.Equal(("iep.sessions.day_after_end", "2030-02-04"), (Text(after, "code"), Text(after, "lastDay")));
        Assert.Empty(OnDays(await WeekAsync(w.Huda, iep)));

        // Today, and the last day of the grace period.
        Assert.Equal(Today, Text(await ReadAsync(TryPlanAsync(w.Huda, session, Today)), "plannedDate"));
        Assert.Equal("2030-02-04", Text(await ReadAsync(TryPlanAsync(w.Huda, session, "2030-02-04")), "plannedDate"));

        // The day that it has is no change, also when the branch would no longer allow it.
        await SchoolWorld.AddDayOffAsync(w.Huda, Riyadh, "إجازة", "2030-02-04");
        await ReadAsync(TryPlanAsync(w.Huda, session, "2030-02-04"));
        await ReadAsync(TryPlanAsync(w.Huda, session, null));
    }

    [Fact]
    public async Task AfterAMove_TheCalendarOfTheNewBranchCounts_AndItsSupervisorSetsTheDay()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement session = (await SessionsOfAsync(w.Huda, iep, Assert.Single(SessionServices(iep))))[0];
        await SchoolWorld.SetSchoolDaysAsync(w.Omar, Jeddah, "saturday", "sunday", "monday", "tuesday", "wednesday");
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.no_school_day", TryPlanAsync(w.Layla, session, "2030-01-19"));

        await MoveBranchAsync(w);

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryPlanAsync(w.Huda, session, Wednesday));
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.sessions.no_school_day", TryPlanAsync(w.Omar, session, Thursday));
        await ReadAsync(TryPlanAsync(w.Omar, session, "2030-01-19"));
        JsonElement week = await WeekAsync(w.Omar, iep, "2030-01-19");
        Assert.Equal(("2030-01-19", "2030-01-23"), (Text(week, "startDate"), Text(week, "endDate")));
        Assert.Equal("2030-01-19", Assert.Single(OnDays(week)).Date);
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Incomplete")]
    [InlineData("Complete")]
    [InlineData("NotHeld")]
    public async Task OnlyAPlannedSession_GetsAnotherDay(string status)
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday));
        await SetSessionStatusAsync(service, 1, status);
        JsonElement session = (await SessionsOfAsync(w.Huda, iep, service))[0];

        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_planned", TryPlanAsync(w.Huda, session, Thursday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "iep.sessions.not_planned", TryPlanAsync(w.Huda, session, null));

        Assert.Equal($"1@{Wednesday}:{status} 2 3 4", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task OfTwoWhoSetADayAtOnce_TheSecondIsRefused_AndAStudentWhoMovedMeanwhileIsOutOfReach()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement session = (await SessionsOfAsync(w.Huda, iep, Assert.Single(SessionServices(iep))))[0];

        HttpResponseMessage[] answers = await InTurnAsync(
            w, () => TryPlanAsync(w.Huda, session, Wednesday, Version(session)), () => TryPlanAsync(w.Layla, session, Thursday, Version(session)));

        await ReadAsync(Task.FromResult(answers[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(answers[1]));
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, AfterAnotherChangeAsync(
            w, "update students.students set \"BranchId\" = (select \"Id\" from organization.branches where \"Code\" = 'JED') where \"Id\" = @student",
            () => TryPlanAsync(w.Huda, session, Thursday)));
        Assert.Equal(Wednesday, Assert.Single(OnDays(await WeekAsync(w.Layla, iep))).Date);
    }
}
