using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 97: which sessions need rescheduling and why, who sees them, and who is told. Huda is the Supervisor in Riyadh.</summary>
public sealed class NeedsReschedulingTests(ApiFactory factory) : ReschedulingTestBase(factory)
{
    [Fact]
    public async Task ANewDayOff_SendsTheSessionsOfThatDay_AndNoneIsNotHeldOrLost()
    {
        using Planned p = await ApprovedAsync();
        Assert.Empty(await WaitingAsync(p.Huda));

        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "اليوم الوطني", Wednesday);

        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Huda));
        Assert.Equal([$"1@{Wednesday} DayOff"], await WrittenAsync(item));
        Assert.Equal("اليوم الوطني / " + SchoolWorld.DayOffEn, DayOffIn(item.GetProperty("reasons")[0]));
        Assert.Equal((Today, p.World.Student, p.MohamedId, "Entry SPEECH"),
            (Text(item, "waitingSince"), Id(item.GetProperty("student")), Id(item.GetProperty("teacher")), Text(item.GetProperty("service"), "nameEn")));
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3 4", await LineOfAsync(p.Mohamed, p.Iep, p.Speech));
    }

    [Fact]
    public async Task AnAbsence_SendsTheSessionsOfThatTeacherOnItsDays_AndNoOthers()
    {
        using Planned p = await PlannedAsync();
        (HttpClient Client, Guid Id, JsonElement Service) rami = await RamiAsync(p);
        using HttpClient ramis = rami.Client;
        await PlaceAsync(p.Huda, p.Service, Today);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Thursday);
        await PlaceAsync(p.Huda, Id(rami.Service), Wednesday);
        await ApproveWeekAsync(p.Huda);

        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday, Thursday);

        JsonElement[] items = await ToRescheduleAsync(p.Huda);
        Assert.Equal([$"2@{Wednesday} StaffAbsent", $"3@{Thursday} StaffAbsent"], await WrittenAsync(items));
        Assert.All(items, i => Assert.Equal(p.MohamedId, Id(i.GetProperty("teacher"))));
    }

    /// <summary>It is worked out from what is true now, so a cause that goes needs nobody to undo it, and one that stays keeps the session in the list.</summary>
    [Fact]
    public async Task ASessionLeavesTheList_WhenTheLastOfItsCausesIsOver()
    {
        using Planned p = await ApprovedAsync();
        Guid absence = await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        MoveToDate(Today, 20);
        MoveToDate(Wednesday, 7);
        using HttpClient huda = await LaterAsync("huda");
        Guid dayOff = await SchoolWorld.AddDayOffAsync(huda, Riyadh, "إجازة", Wednesday);
        JsonElement both = Assert.Single(await ToRescheduleAsync(huda));
        Assert.Equal(($"1@{Wednesday} DayOff+StaffAbsent", Today), ((await WrittenAsync(both))[0], Text(both, "waitingSince")));

        // The absence is over, and the Day off still stands. It waits since that came.
        await SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{absence}", null, HttpStatusCode.NoContent);
        JsonElement one = Assert.Single(await ToRescheduleAsync(huda));
        Assert.Equal(($"1@{Wednesday} DayOff", Wednesday), ((await WrittenAsync(one))[0], Text(one, "waitingSince")));

        await SendAsync(huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{dayOff}", null, HttpStatusCode.NoContent);
        Assert.Empty(await WaitingAsync(huda));
    }

    [Fact]
    public async Task TheList_IsByPriority_AndThenByDay()
    {
        using Planned p = await PlannedAsync();
        await PlaceAsync(p.Huda, p.Service, Wednesday, priority: "Low");
        await PlaceAsync(p.Huda, p.Service, Thursday);
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await PlaceAsync(p.Huda, p.Service, Thursday, priority: "High");
        await ApproveWeekAsync(p.Huda);

        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday, Thursday);

        JsonElement[] items = await ToRescheduleAsync(p.Huda);
        Assert.Equal(["High", "Normal", "Normal", "Low"], items.Select(i => Text(i, "priority")));
        int[] numbers = await Task.WhenAll(items.Select(NumberOfAsync));
        Assert.Equal([4, 3, 2, 1], numbers);
    }

    [Fact]
    public async Task OnlyPlannedSessionsFromTodayOn_AreInIt_AndNoPlaceOfADraft()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Today), (2, Today), (3, Today));
        await PlaceAsync(p.Huda, p.Service, Wednesday);
        await StartAndLeaveAsync(p.Mohamed, await NumberedAsync(p, 1));
        await ReadAsync(TryNotHeldAsync(p.Mohamed, await NumberedAsync(p, 2)));

        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Today, Wednesday);
        Assert.Equal([$"3@{Today} DayOff"], await WaitingAsync(p.Huda));

        // The draft says it on the place itself, and tomorrow the one of today needs recording.
        Assert.Equal(["4:iep.sessions.day_off"], ProblemsIn(await ScheduleAsync(p.Huda)));
        MoveToDate(Wednesday, 7);
        using HttpClient huda = await LaterAsync("huda");
        Assert.Empty(await WaitingAsync(huda));
    }

    /// <summary>The grace period is 7 days, so with the 18th as its end the 25th is the last day that a session can have.</summary>
    [Fact]
    public async Task AnEarlierEndDate_SendsTheSessionsAfterItsLastDay_AndRemovesNoneThatHasADay()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Wednesday), (2, NextThursday), (3, "2030-01-27"));

        // The Supervisor is told how many, and another number than that is asked about again.
        foreach (int? confirmed in new int?[] { null, 0 })
        {
            JsonElement asked = await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, "2030-01-18", confirmed: confirmed), HttpStatusCode.Conflict);
            Assert.Equal(("iep.end_date.moves_earlier", 1), (Text(asked, "code"), Number(asked, "count")));
        }

        JsonElement read = await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, "2030-01-18", confirmed: 1));

        // One week is two sessions. Only the one without a day went.
        Assert.Equal(2, Number(SessionServices(read)[0], "totalSessions"));
        Assert.Equal($"1@{Wednesday} 2@{NextThursday} 3@2030-01-27", await LineOfAsync(p.Huda, p.Iep, p.Speech));
        Assert.Contains(("sessions", "4", "3"), ChangesOf((await HistoryAsync(p.Huda, p.Iep))[0]));
        Assert.Equal(["3@2030-01-27 AfterEnd"], await WaitingAsync(p.Huda));

        // It waits since the first of the two moves, and the other one since the second.
        MoveToDate(Wednesday, 7);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryMoveEndAsync(huda, p.Iep, Wednesday, confirmed: 1));
        JsonElement[] items = await ToRescheduleAsync(huda);
        Assert.Equal([$"2@{NextThursday} AfterEnd", "3@2030-01-27 AfterEnd"], await WrittenAsync(items));
        Assert.Equal([Wednesday, Today], items.Select(i => Text(i, "waitingSince")));

        await ReadAsync(TryMoveEndAsync(huda, p.Iep, End));
        Assert.Empty(await WaitingAsync(huda));
    }

    [Fact]
    public async Task TheEndDate_DoesNotMoveBeforeASessionThatIsRecorded()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, NextMonday));
        await ReadAsync(TryNotHeldAsync(p.Mohamed, await NumberedAsync(p, 1)));

        JsonElement refused = await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, NextSunday, confirmed: 0), HttpStatusCode.BadRequest);

        Assert.Equal(("iep.end_date.too_early", NextMonday), (Text(refused, "code"), Text(refused, "earliest")));
        await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, NextMonday, confirmed: 0));
    }

    /// <summary>It was to be held in the days of grace, after the end that the IEP gets too.</summary>
    [Fact]
    public async Task ALaterEndDate_IsNotRefusedByASessionThatIsRecordedAfterIt()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, "2030-02-03"));
        await ReadAsync(TryNotHeldAsync(p.Mohamed, await NumberedAsync(p, 1)));

        JsonElement read = await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, "2030-01-30"));

        Assert.Equal("2030-01-30", Text(read, "endDate"));
    }

    /// <summary>The grace period is 7 days.</summary>
    [Fact]
    public async Task WhenAReopenedIepEndsEarlier_TheSessionsAfterItsLastDay_AreInTheList()
    {
        using Planned p = await PlannedAsync();
        await PlanAsync(p.Huda, p.Iep, p.Speech, (1, Wednesday), (2, "2030-01-24"), (3, "2030-01-27"), (4, "2030-02-03"));
        await ReadAsync(TryCancelIepAsync(p.Huda, p.Iep));
        Assert.Empty(await WaitingAsync(p.Huda));

        await ReadAsync(TryReopenAsync(p.Huda, p.Iep, Thursday));

        JsonElement[] items = await ToRescheduleAsync(p.Huda);
        Assert.Equal(["3@2030-01-27 AfterEnd", "4@2030-02-03 AfterEnd"], await WrittenAsync(items));
        Assert.All(items, i => Assert.Equal(Today, Text(i, "waitingSince")));

        // A later end date takes the cause away.
        await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, End));
        Assert.Empty(await WaitingAsync(p.Huda));
    }

    [Fact]
    public async Task ALaterEndDate_KeepsTheDaysOfWhatIsPlanned_AndTheNewSessionsHaveNone()
    {
        using Planned p = await ApprovedAsync();
        await StartAndLeaveAsync(p.Mohamed, await NumberedAsync(p, 3));

        await ReadAsync(TryMoveEndAsync(p.Huda, p.Iep, "2030-02-04"));

        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3:Draft 4 5 6", await LineOfAsync(p.Mohamed, p.Iep, p.Speech));
        Assert.Empty(await WaitingAsync(p.Huda));
    }

    [Fact]
    public async Task OnlyTheSupervisorsOfTheBranch_AndTheHeadSupervisor_SeeTheList()
    {
        using Planned p = await ApprovedAsync();
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        JsonElement item = Assert.Single(await ToRescheduleAsync(p.Layla));
        using HttpClient guardian = await GuardianAsync(SalemsPhone);

        // For the Supervisor of another branch there is no such branch.
        foreach ((HttpClient client, HttpStatusCode expected) in new[]
        {
            (p.Mohamed, HttpStatusCode.Forbidden), (p.World.Ahmed, HttpStatusCode.Forbidden), (guardian, HttpStatusCode.Forbidden),
            (p.World.Omar, HttpStatusCode.NotFound),
        })
        {
            Assert.Equal(expected, (await client.GetAsync(TestApi.Url(ScheduleUrl("/to-reschedule")))).StatusCode);
            Assert.Equal(expected, (await client.GetAsync(TestApi.Url(ChoiceUrl(item)))).StatusCode);
        }

        // Nor do they decide on it.
        JsonElement session = await SessionAsync(p.Mohamed, item);
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryPlanAsync(p.Mohamed, session, Thursday));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TrySubstituteAsync(p.Mohamed, session, p.MohamedId));
        Assert.Empty(await WaitingAsync(p.World.Omar, Jeddah));
        await AssertRefusedAsync(HttpStatusCode.NotFound, NotInTheWeek, p.World.Omar.GetAsync(TestApi.Url(ChoiceUrl(item, branch: Jeddah))));
    }

    [Fact]
    public async Task TheOtherSupervisorsAreTold_OfANewDayOff_WithTheNumberOfSessions()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);

        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "اليوم الوطني", Wednesday, Thursday);
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(reem, DayOffKey));
        Assert.Equal("/iep/class-schedule?reschedule=true", Text(told, "link"));
        Assert.All(["اليوم الوطني", Wednesday, Thursday, ": 2."], part => Assert.Contains(part, Text(told, "bodyAr"), StringComparison.Ordinal));
        Assert.Contains($"(\u2068{SchoolWorld.DayOffEn}\u2069)", Text(told, "bodyEn"), StringComparison.Ordinal);
        foreach (HttpClient other in new[] { p.Huda, p.World.Omar, p.Mohamed })
        {
            Assert.Empty(await ToldAsync(other, DayOffKey));
        }

        // Without a session on it nobody is.
        await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", NextMonday);
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(reem, DayOffKey));
    }

    [Fact]
    public async Task NobodyIsTold_OfADayOffOrAnAbsence_ThatIsRemovedAgainByThen()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        await DrainOutboxAsync();

        Guid dayOff = await SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday);
        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.DaysOff(Riyadh)}/{dayOff}", null, HttpStatusCode.NoContent);
        Guid absence = await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{absence}", null, HttpStatusCode.NoContent);
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(reem, DayOffKey));
        Assert.Empty(await ToldAsync(reem, AbsenceKey));
    }

    /// <summary>Another one gives a session its day while the message is on its way, and has the lock of the branch.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASessionThatGetsADayAtOnce_IsInTheNumberTheyAreTold(bool dayOff)
    {
        using Planned p = await PlannedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);
        await DrainOutboxAsync();
        await (dayOff ? SchoolWorld.AddDayOffAsync(p.Huda, Riyadh, "إجازة", Wednesday) : SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday));

        await AfterAnotherChangeInTheBranchAsync(
            "update iep.iep_sessions set \"PlannedDate\" = date '2030-01-16' where \"SessionServiceId\" = @service and \"Number\" = 1", DeliverAsync,
            ("service", p.Service));

        Assert.Contains(": 1.", Text(Assert.Single(await ToldAsync(reem, dayOff ? DayOffKey : AbsenceKey)), "bodyAr"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOtherSupervisorsAreTold_OfAnAbsence_WhoOnWhichDaysAndHowMany()
    {
        using Planned p = await ApprovedAsync();
        using HttpClient reem = await StaffAsync(p.World.Ahmed, "reem", Supervisor, Riyadh);

        // No session of his is on Monday.
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, NextMonday);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(reem, AbsenceKey));

        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday, Thursday);
        await DrainOutboxAsync();

        JsonElement told = Assert.Single(await ToldAsync(reem, AbsenceKey));
        string mohamed = Text((await ToRescheduleAsync(p.Huda))[0].GetProperty("teacher"), "fullName")!;
        Assert.All([mohamed, Wednesday, Thursday, ": 2."], part => Assert.Contains(part, Text(told, "bodyAr"), StringComparison.Ordinal));
        Assert.Empty(await ToldAsync(p.Huda, AbsenceKey));
        Assert.Empty(await ToldAsync(p.Mohamed, AbsenceKey));
    }

    [Fact]
    public async Task ReadingTheList_TakesTheSameQueries_HoweverManyThereAre()
    {
        using Planned p = await ApprovedAsync();
        await CopyForAnotherStudentAsync(p.World, p.Iep, "1800000002");
        Guid absence = await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday);
        await ToRescheduleAsync(p.Huda);
        using QueryCounter queries = new();
        Assert.Equal(2, (await ToRescheduleAsync(p.Huda)).Length);
        int forTwo = queries.Count;
        await SendAsync(p.Huda, HttpMethod.Delete, $"{SchoolWorld.Absences(Riyadh)}/{absence}", null, HttpStatusCode.NoContent);
        await SchoolWorld.MarkAbsentAsync(p.Huda, Riyadh, p.MohamedId, Wednesday, Thursday);
        await ToRescheduleAsync(p.Huda);
        queries.Reset();

        Assert.Equal(4, (await ToRescheduleAsync(p.Huda)).Length);
        Assert.Equal(forTwo, queries.Count);
    }
}
