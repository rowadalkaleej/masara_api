using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 88: an Active IEP has as many sessions as its services say, after every edit that changes how many that are. Which ones go,
/// what has to be confirmed, and that recorded ones stay as they are.</summary>
public sealed class SessionTotalTests(ApiFactory factory) : SessionTestBase(factory)
{
    [Theory]
    [InlineData("Draft")]
    [InlineData("Incomplete")]
    [InlineData("Complete")]
    [InlineData("NotHeld")]
    public async Task AHigherTotal_AddsPlannedOnes_AndALowerOneTakesThoseWithoutADay_ButNeverARecordedOne(string status)
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday));
        await SetSessionStatusAsync(service, 3, status);
        string recorded = await RowOfAsync(service, status);

        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 6));
        Assert.Equal($"1@{Wednesday} 2 3:{status} 4 5 6", await LineOfAsync(w.Huda, iep, service));

        // The last numbers go first. The recorded one keeps its number, and nothing had to be confirmed.
        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 2));
        Assert.Equal($"1@{Wednesday} 3:{status}", await LineOfAsync(w.Huda, iep, service));
        Assert.Equal([("totalByHand", "6", "2"), ("sessions", "6", "2")], ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
        Assert.Equal(recorded, await RowOfAsync(service, status));
    }

    [Fact]
    public async Task WhenOneWithADayHasToGo_NothingIsSaved_UntilTheSupervisorConfirmsTheseDays()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, NextSunday), (2, Wednesday), (4, Thursday));
        string before = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        int lines = (await HistoryAsync(w.Huda, iep)).Length;

        // The one without a day goes, and then the latest days.
        JsonElement refused = await ReadAsync(TryTotalAsync(w.Huda, iep, service, 1), HttpStatusCode.Conflict);
        Assert.Equal((RemovesDays, 2), (Text(refused, "code"), Number(refused, "count")));
        Assert.Equal([Thursday, NextSunday], DaysOf(refused));
        await AssertRefusedAsync(HttpStatusCode.Conflict, RemovesDays, TryTotalAsync(w.Huda, iep, service, 1, NextSunday));
        await AssertRefusedAsync(HttpStatusCode.Conflict, RemovesDays, TryTotalAsync(w.Huda, iep, service, 1, NextSunday, Wednesday));
        Assert.Equal(before, (await OnlyIepAsync(w.Huda, w.Student)).GetRawText());
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);
        Assert.Equal($"1@{NextSunday} 2@{Wednesday} 3 4@{Thursday}", await LineOfAsync(w.Huda, iep, service));

        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 1, DaysOf(refused)));

        Assert.Equal($"1@{Wednesday}", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task ADayThatWasSetSinceTheSupervisorLooked_IsAskedAboutAgain_AlsoWhenTwoAreOnTheSameDay()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Wednesday), (3, Wednesday));
        string[] seen = DaysOf(await ReadAsync(TryTotalAsync(w.Huda, iep, service, 2), HttpStatusCode.Conflict));
        Assert.Equal([Wednesday], seen);

        await PlanAsync(w.Layla, iep, service, (4, Wednesday));

        JsonElement again = await ReadAsync(TryTotalAsync(w.Huda, iep, service, 2, seen), HttpStatusCode.Conflict);
        Assert.Equal((RemovesDays, 2), (Text(again, "code"), Number(again, "count")));
        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 2, DaysOf(again)));
        Assert.Equal($"1@{Wednesday} 2@{Wednesday}", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task ATotalByHand_IsNotBelowTheRecordedOnes_AndACalculatedOneThatIs_LeavesThemAndNoPlannedOne()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w, sessionsPerWeek: 3);
        JsonElement service = Assert.Single(SessionServices(iep));
        foreach (int number in new[] { 1, 2, 5 })
        {
            await HoldAsync(w.Mohamed, iep, service, number);
        }

        JsonElement refused = await ReadAsync(TryTotalAsync(w.Huda, iep, service, 2), HttpStatusCode.Conflict);
        Assert.Equal(("iep.sessions.total_below_recorded", 3), (Text(refused, "code"), Number(refused, "recorded")));
        Assert.Equal(6, await CountSessionsAsync());

        // Once a week for two weeks are two.
        JsonElement read = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Weekly(service, 1)));
        Assert.Equal(2, Number(SessionServices(read)[0], "totalSessions"));
        Assert.Equal("1:Complete 2:Complete 5:Complete", await LineOfAsync(w.Huda, iep, service));

        // One more is one more than there are, and the total has only that one more. It takes the first number that is free.
        read = await ReadAsync(TryAddExtraAsync(w.Huda, iep, service));
        Assert.Equal(3, Number(SessionServices(read)[0], "totalSessions"));
        Assert.Equal("1:Complete 2:Complete 3 5:Complete", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task AChangeAndTheEndOfAService_AskForTheSameConfirmation_AndAnEndedOneGetsNoNewSessions()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Thursday), (3, NextSunday), (4, "2030-01-21"));

        await AssertRefusedAsync(HttpStatusCode.Conflict, RemovesDays, TryPutAsync(w.Huda, iep, UrlOf(service), Weekly(service, 1)));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Weekly(service, 1, NextSunday, "2030-01-21")));
        Assert.Equal($"1@{Wednesday} 2@{Thursday}", await LineOfAsync(w.Huda, iep, service));

        // Its last day is today: one week is left of it.
        JsonElement refused = await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/end"), new { endDate = Today }), HttpStatusCode.Conflict);
        Assert.Equal((RemovesDays, Thursday), (Text(refused, "code"), Assert.Single(DaysOf(refused))));
        JsonElement read = await ReadAsync(TryPostAsync(w.Huda, iep, UrlOf(service, "/end"), new { endDate = Today, confirmedDays = DaysOf(refused) }));
        Assert.True(Is(SessionServices(read)[0], "hasEnded"));
        Assert.Equal($"1@{Wednesday}", await LineOfAsync(w.Huda, iep, service));

        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 9));
        Assert.Equal((1, 1, 0), CountsOf(Assert.Single(ServicesIn(await WeekAsync(w.Huda, iep)))));

        // Taken back, it runs again and has what its total says.
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Weekly(service, 1)));
        Assert.Equal((9, 1, 8), CountsOf(Assert.Single(ServicesIn(await WeekAsync(w.Huda, iep)))));
    }

    [Fact]
    public async Task AnotherLengthAndAnotherProvider_GoToThePlannedOnes_WhichKeepTheirDay()
    {
        using SectionWorld w = await TuesdayAsync();
        using HttpClient rami = await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh);
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Thursday));
        await HoldAsync(w.Mohamed, iep, service, 1);
        string recorded = await RowOfAsync(service, "Complete");

        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Session(Id(service.GetProperty("service")), null, "Individual", 2, 60)));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"), new { providerId = ramiId }));

        JsonElement[] sessions = await SessionsOfAsync(rami, iep, service);
        Assert.Equal([(45, w.MohamedId), (60, ramiId), (60, ramiId), (60, ramiId)], sessions.Select(s => (Number(s, "minutes") ?? 0, Id(s.GetProperty("provider")))));
        Assert.Equal([Wednesday, Thursday, null, null], sessions.Select(s => Text(s, "plannedDate")));
        Assert.Equal([false, true, true, true], sessions.Select(s => Is(s, "isMine")));
        Assert.Equal(recorded, await RowOfAsync(service, "Complete"));
        Assert.Contains(("sessionsMoved", null, "3"), ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
    }

    [Fact]
    public async Task APlannedOneWhoseDayHasPassed_StaysWithThePreviousProvider_UntilItGetsAnotherDayOrNone()
    {
        using SectionWorld w = await TuesdayAsync();
        (await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh)).Dispose();
        Guid ramiId = await JoinCareTeamAsync(w.World, "rami@masara.test");
        JsonElement iep = await ActiveAsync(w, sessionsPerWeek: 3);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Today), (2, Today), (3, Wednesday), (4, Thursday));
        MoveToDate(Wednesday, 10);
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient rami = await LaterAsync("rami");

        // Those of yesterday stay. That of today, the later one and the two without a day go.
        await ReadAsync(TryPutAsync(huda, iep, UrlOf(service, "/provider"), new { providerId = ramiId }));
        Assert.Equal([w.MohamedId, w.MohamedId, ramiId, ramiId, ramiId, ramiId], await ProvidersAsync());
        Assert.Contains(("sessionsMoved", null, "4"), ChangesOf((await HistoryAsync(huda, iep))[0]));
        Assert.Equal(2, Number(Assert.Single(await ItemsAsync(mohamed, "/api/v1/iep/sessions/mine")), "sessions"));
        Assert.Equal(4, Number(Assert.Single(await ItemsAsync(rami, "/api/v1/iep/sessions/mine")), "sessions"));

        // A later edit does not move them either, and says nothing of it.
        await ReadAsync(TryTotalAsync(huda, iep, service, 7));
        Assert.Equal([w.MohamedId, w.MohamedId, ramiId, ramiId, ramiId, ramiId, ramiId], await ProvidersAsync());
        Assert.DoesNotContain("sessionsMoved", ChangesOf((await HistoryAsync(huda, iep))[0]).Select(c => c.Field));

        // They are no longer in the past.
        await PlanAsync(huda, iep, service, (1, Thursday));
        await ReadAsync(TryPlanAsync(huda, (await SessionsOfAsync(huda, iep, service))[1], null));
        Assert.All(await ProvidersAsync(), p => Assert.Equal(ramiId, p));
        Assert.Empty(await ItemsAsync(mohamed, "/api/v1/iep/sessions/mine"));

        async Task<Guid[]> ProvidersAsync() => [.. (await SessionsOfAsync(huda, iep, service)).Select(s => Id(s.GetProperty("provider")))];
    }

    [Fact]
    public async Task ALaterEndDate_BringsNewOnes_ToTheServicesThatRunLongerByIt()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (4, Wednesday));

        await ReadAsync(TryMoveEndAsync(w.Huda, iep, "2030-02-04"));

        Assert.Equal($"1 2 3 4@{Wednesday} 5 6", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task AnIepThatEnded_HasItsPlannedSessionsNotHeld_AndAnEarlierEndDateOfAReopening_TakesOnlyThoseWithoutADay()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Thursday), (3, NextSunday));
        await ReadAsync(TryCancelIepAsync(w.Huda, iep));
        Assert.Equal($"1@{Wednesday}:NotHeld 2@{Thursday}:NotHeld 3@{NextSunday}:NotHeld 4:NotHeld", await LineOfAsync(w.Mohamed, iep, service));
        Assert.Empty(await ItemsAsync(w.Mohamed, "/api/v1/iep/sessions/mine"));

        // It ends sooner than before: one week is two sessions, and three have a day.
        JsonElement read = await ReadAsync(TryReopenAsync(w.Huda, iep, NextSunday));
        Assert.Equal(2, Number(SessionServices(read)[0], "totalSessions"));
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3@{NextSunday}", await LineOfAsync(w.Huda, iep, service));
        Assert.Contains(("sessions", "4", "3"), ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
        Assert.Equal(3, Number(Assert.Single(await ItemsAsync(w.Mohamed, "/api/v1/iep/sessions/mine")), "sessions"));

        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        await ReadAsync(TryReopenAsync(w.Huda, iep, End));
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3@{NextSunday} 4", await LineOfAsync(w.Huda, iep, service));
        Assert.Contains(("sessions", "3", "4"), ChangesOf((await HistoryAsync(w.Huda, iep))[0]));
    }

    [Fact]
    public async Task AfterAMove_TheSupervisorOfTheNewBranch_ConfirmsAndReopens()
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Thursday), (3, NextSunday), (4, "2030-01-21"));
        await MoveBranchAsync(w);

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryTotalAsync(w.Huda, iep, service, 3, "2030-01-21"));
        await AssertRefusedAsync(HttpStatusCode.Conflict, RemovesDays, TryTotalAsync(w.Omar, iep, service, 3));
        await ReadAsync(TryTotalAsync(w.Omar, iep, service, 3, "2030-01-21"));
        await ReadAsync(TryTotalAsync(w.Omar, iep, service, null));
        await ReadAsync(TryCancelIepAsync(w.Omar, iep));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, TryReopenAsync(w.Huda, iep, NextSunday));

        // The fourth one, which the calculated total had brought back, has no day.
        await ReadAsync(TryReopenAsync(w.Omar, iep, NextSunday));
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3@{NextSunday}", await LineOfAsync(w.Omar, iep, service));
    }

    /// <summary>The session with the last number is the one that a lower total takes.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALowerTotal_AndADayThatIsSetAtOnce_NeverLoseADayThatNobodyConfirmed(bool dayFirst)
    {
        using SectionWorld w = await TuesdayAsync();
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Wednesday), (3, Wednesday));
        JsonElement last = (await SessionsOfAsync(w.Huda, iep, service))[3];
        Func<Task<HttpResponseMessage>> plan = () => TryPlanAsync(w.Layla, last, Thursday);
        Func<Task<HttpResponseMessage>> lower = () => TryTotalAsync(w.Huda, iep, service, 3);

        HttpResponseMessage[] answers = await InTurnAsync(w, dayFirst ? [plan, lower] : [lower, plan]);

        await ReadAsync(Task.FromResult(answers[0]));
        if (dayFirst)
        {
            JsonElement refused = await ReadAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict);
            Assert.Equal([Thursday], DaysOf(refused));
            Assert.Equal(4, await CountSessionsAsync());
        }
        else
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, Task.FromResult(answers[1]));
            Assert.Equal(3, await CountSessionsAsync());
        }
    }

    [Fact]
    public async Task TheDatabase_KeepsANumberOnceInAService()
    {
        using SectionWorld w = await TuesdayAsync();
        await ActiveAsync(w);

        Npgsql.PostgresException refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => Factory.ExecuteAsync("update iep.iep_sessions set \"Number\" = 1 where \"Number\" = 2"));

        Assert.Equal("ux_iep_sessions_number", refused.ConstraintName);
    }

    /// <summary>All four have a day, and with one week the total is two.</summary>
    [Fact]
    public async Task AnExtraSession_AfterAnEarlierEnd_IsOneMore_AlsoOnceTheEndMovesBack()
    {
        using SectionWorld w = await TuesdayAsync();
        (JsonElement iep, JsonElement service, string line) = await EndedEarlierAsync(w);

        JsonElement read = await ReadAsync(TryAddExtraAsync(w.Huda, iep, service));

        Assert.Equal((3, 1), (Number(SessionServices(read)[0], "totalSessions"), Number(SessionServices(read)[0], "extraSessions")));
        Assert.Equal($"{line} 5", await LineOfAsync(w.Huda, iep, service));

        read = await ReadAsync(TryMoveEndAsync(w.Huda, iep, End));
        Assert.Equal((5, 1), (Number(SessionServices(read)[0], "totalSessions"), Number(SessionServices(read)[0], "extraSessions")));
        Assert.Equal($"{line} 5", await LineOfAsync(w.Huda, iep, service));
    }

    [Fact]
    public async Task WhatIsBeyondTheTotalAfterAnEarlierEnd_IsAskedAboutOnlyByAnEditThatMakesFewer()
    {
        using SectionWorld w = await TuesdayAsync();
        (await StaffAsync(w.Ahmed, "rami", Teacher, Riyadh)).Dispose();
        Guid rami = await JoinCareTeamAsync(w.World, "rami@masara.test");
        (JsonElement iep, JsonElement service, string line) = await EndedEarlierAsync(w);

        // Another provider, another length and a total that grows, from two to three.
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service, "/provider"), new { providerId = rami }));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service),
            new { serviceId = Id(service.GetProperty("service")), sessionsPerWeek = 2, sessionMinutes = 30, mode = "Individual" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Weekly(service, 3)));
        Assert.Equal(line, await LineOfAsync(w.Huda, iep, service));

        // From three to one a week.
        JsonElement refused = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(service), Weekly(service, 1)), HttpStatusCode.Conflict);
        Assert.Equal(RemovesDays, Text(refused, "code"));
        Assert.Equal([Thursday, NextSunday, "2030-01-21"], DaysOf(refused));

        // A total by hand is a number of sessions itself, also when it is not lower than the calculated one.
        refused = await ReadAsync(TryTotalAsync(w.Huda, iep, service, 3), HttpStatusCode.Conflict);
        Assert.Equal(["2030-01-21"], DaysOf(refused));
        await ReadAsync(TryTotalAsync(w.Huda, iep, service, 3, DaysOf(refused)));
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3@{NextSunday}", await LineOfAsync(w.Huda, iep, service));
    }

    /// <summary>The IEP with its end on Sunday instead of a week later. Each of its four sessions has a day that still holds, with the days of grace.</summary>
    private async Task<(JsonElement Iep, JsonElement Service, string Line)> EndedEarlierAsync(SectionWorld w)
    {
        JsonElement iep = await ActiveAsync(w);
        JsonElement service = Assert.Single(SessionServices(iep));
        await PlanAsync(w.Huda, iep, service, (1, Wednesday), (2, Thursday), (3, NextSunday), (4, "2030-01-21"));
        await ReadAsync(TryMoveEndAsync(w.Huda, iep, NextSunday, confirmed: 0));
        string line = await LineOfAsync(w.Huda, iep, service);
        Assert.Equal($"1@{Wednesday} 2@{Thursday} 3@{NextSunday} 4@2030-01-21", line);
        return (iep, service, line);
    }

    private static object Weekly(JsonElement service, int sessionsPerWeek, params string[] confirmedDays) =>
        new { serviceId = Id(service.GetProperty("service")), sessionsPerWeek, sessionMinutes = 45, mode = "Individual", confirmedDays };

    /// <summary>The whole row of the one recorded session, its version included.</summary>
    private Task<string> RowOfAsync(JsonElement service, string status) => Factory.ScalarAsync<string>(
        "select concat(s.xmin::text, row_to_json(s)::text) from iep.iep_sessions s where \"SessionServiceId\" = @service and \"Status\" = @status",
        ("service", Id(service)), ("status", status));
}
