using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;
using Integration.Tests.Students;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 87: what the printed IEP holds, who prints it, and the calendar of weeks 1 to 20. 15 January 2030 is a Tuesday, and
/// a branch has school from Sunday to Thursday unless it says otherwise.</summary>
public sealed class IepPrintTests(ApiFactory factory) : IepSectionTestBase(factory)
{
    [Fact]
    public async Task ASupervisorPrints_AndEachPrintIsLogged_ForTheSupervisorsOnly()
    {
        using SectionWorld w = await SectionWorldAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        int lines = (await HistoryAsync(w.Huda, iep)).Length;
        await AssertOnlySupervisorsAsync(w, iep, (HttpMethod.Get, "print", null), (HttpMethod.Get, "printings", null));
        Assert.Equal((true, false), (Is(await OnlyIepAsync(w.Huda, w.Student), "canPrint"), Is(await OnlyIepAsync(w.Mohamed, w.Student), "canPrint")));

        JsonElement print = await PrintAsync(w.Huda, iep);
        await PrintAsync(w.Layla, iep);

        Assert.Equal((InDays(0), "huda"), (Text(print, "printedOn"), NameOf(print.GetProperty("printedBy"))));
        JsonElement[] printings = await ListAsync(w.Huda, $"{IepUrl(Id(iep))}/printings");
        Assert.Equal(["layla", "huda"], printings.Select(p => NameOf(p.GetProperty("printedBy"))));
        AssertNow(printings[0], "printedAt");

        // Printing is no edit.
        Assert.Equal(lines, (await HistoryAsync(w.Huda, iep)).Length);

        // Without the log nothing is printed.
        await WhileNoRowCanBeAddedAsync("iep_printings", async () =>
            Assert.Equal(HttpStatusCode.InternalServerError, (await w.Huda.GetAsync(TestApi.Url($"{IepUrl(Id(iep))}/print"))).StatusCode), "iep");
    }

    [Fact]
    public async Task ThePrint_HasTheIep_WithoutMedications_AndWithoutWhatIsNotDecided()
    {
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        (Guid social, Guid time) = (await ServiceAsync(w, "SOCIAL"), await AccommodationAsync(w, "TIME"));
        JsonElement iep = await DraftAsync(w);
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/support-services", Support(social, w.MohamedId)));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "suggestions/accommodations", new { accommodationId = time, forAllSubjects = true }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/staff-note", new { text = "حساسية" }));
        await ReadAsync(TryPutAsync(w.Huda, iep, "medical-support/medications", new { text = "METHYL-TEST 5 mg" }));
        await ReadAsync(TryWriteAsync(w.Mohamed, iep, ["Entry NAME"]));
        iep = await ActivateAsync(w, iep);

        // The guardian never sees a review, and a printed copy can reach the family.
        var decisions = Services(iep, "academicServices").Concat(Services(iep)).Select(g => new { goalId = Id(g), decision = "Continue" });
        await ReadAsync(TryPostAsync(w.Huda, iep, "reviews", new { reviewedOn = InDays(0), recommendations = "REVIEW-TEXT", decisions }));

        JsonElement print = await PrintAsync(w.Huda, iep);

        string text = print.GetRawText();
        Assert.All(["METHYL", "REVIEW-TEXT", "medications", "Tells a story", "SOCIAL", "Entry TIME"], hidden => Assert.DoesNotContain(hidden, text, StringComparison.Ordinal));
        JsonElement printed = print.GetProperty("iep");
        Assert.Equal("حساسية", Text(Medical(printed), "staffNote"));
        Assert.Equal(["Entry LOOKS", "Entry SAYS"], ObjectivesOf(printed).Select(o => Text(o.GetProperty("performance"), "en")).Order(StringComparer.Ordinal));

        // The point of the Pending objective is still a point of the IEP.
        Assert.Equal(["Entry NAME"], Uncovered(printed));
        Assert.DoesNotContain(printed.EnumerateObject(), p => p.Name.StartsWith("can", StringComparison.Ordinal) && p.Value.GetBoolean());
    }

    [Fact]
    public async Task ThePrint_HoldsNothingOfTheConsultation()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));
        await ReadAsync(TryPostAsync(w.Mohamed, iep, "consultations", new
        {
            heldOn = InDays(0), participants = "ADVICE-WITH", topic = "ADVICE-TOPIC", outcome = "ADVICE-OUTCOME", notes = "ADVICE-NOTES",
        }));
        string[] written = ["ADVICE-WITH", "ADVICE-TOPIC", "ADVICE-OUTCOME", "ADVICE-NOTES"];
        string whole = (await OnlyIepAsync(w.Huda, w.Student)).GetRawText();
        Assert.All(written, text => Assert.Contains(text, whole, StringComparison.Ordinal));

        JsonElement print = await PrintAsync(w.Huda, iep);

        Assert.DoesNotContain("ADVICE-", print.GetRawText(), StringComparison.Ordinal);
        JsonElement consultation = SectionOf(print.GetProperty("iep"), "consultation");
        Assert.Empty(consultation.GetProperty("entries").EnumerateArray());
        Assert.Equal((false, false), (IsShown(print.GetProperty("iep"), "consultation"), HasEntry(print.GetProperty("iep"), "consultation")));
    }

    [Fact]
    public async Task ADraft_IsPrintedWithoutACalendar_AndAnEndedIepWithOne()
    {
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        JsonElement draft = await PrintAsync(w.Huda, iep);
        Assert.Equal(("Draft", true), (Text(draft.GetProperty("iep"), "status"), IsNull(draft, "calendar")));

        await ReadAsync(TryActivateAsync(w.Huda, iep, InDays(100)));
        await ReadAsync(TryCompleteAsync(w.Huda, iep));

        JsonElement completed = await PrintAsync(w.Huda, iep);
        Assert.Equal("Completed", Text(completed.GetProperty("iep"), "status"));

        // It ended in its first week.
        Assert.Equal(20, WeeksOf(completed).Length);
        Assert.InRange(WeeksOf(completed).Count(k => Is(k, "isInIep")), 0, 1);
    }

    [Fact]
    public async Task TheCalendar_HasTheWeeksOfTheObjectivesAndTheServices()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        await TwoObjectivesAsync(w);
        (Guid speech, Guid social) = (await ServiceAsync(w, "SPEECH"), await ServiceAsync(w, "SOCIAL"));
        await SchoolWorld.AddDayOffAsync(w.Huda, Riyadh, "إجازة", "2030-01-22", "2030-01-23");
        JsonElement iep = await DraftAsync(w);

        // Without dates, from before the start until a Friday, from a Friday on, and wholly after the end.
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-01-01", endDate: "2030-02-01"));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-02-01"));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-06-01"));
        await ReadAsync(TryPostAsync(w.Huda, iep, "support-services", Support(social, w.MohamedId, startDate: "2030-01-20", endDate: "2030-01-20")));

        // The last day is the Thursday of the tenth week.
        iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), "2030-03-21"));
        MoveToDate("2030-01-29", 10);
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryStopAsync(huda, iep, ObjectiveNamed(iep, "SAYS")));

        JsonElement print = await PrintAsync(huda, iep);

        JsonElement[] weeks = WeeksOf(print);
        Assert.Equal(20, weeks.Length);
        Assert.Equal(Enumerable.Range(1, 20), weeks.Select(k => k.GetProperty("number").GetInt32()));
        Assert.Equal(("2030-01-13", "2030-01-17"), DaysOf(weeks[0]));
        Assert.Equal(("2030-03-17", "2030-03-21"), DaysOf(weeks[9]));
        Assert.Equal(Enumerable.Range(1, 20).Select(n => n <= 10), weeks.Select(k => Is(k, "isInIep")));

        // Two days off in the second week. In the first the IEP began on Tuesday.
        Assert.Equal([3, 3, 5], weeks.Take(3).Select(k => k.GetProperty("schoolDays").GetInt32()));
        Assert.Equal([("إجازة", SchoolWorld.DayOffEn)], weeks[1].GetProperty("daysOff").EnumerateArray().Select(d => (Text(d, "nameAr"), Text(d, "nameEn"))));
        Assert.Empty(weeks[2].GetProperty("daysOff").EnumerateArray());

        Assert.Equal([("Entry LOOKS", 1, 10), ("Entry SAYS", 1, 3)], RowsOf(print, "objectives"));
        Assert.Equal(
            [("Entry SPEECH", 1, 10), ("Entry SPEECH", 1, 3), ("Entry SPEECH", 4, 10), ("Entry SPEECH", null, null)], RowsOf(print, "sessionServices"));
        Assert.Equal([("Entry SOCIAL", 2, 2)], RowsOf(print, "supportServices"));
        Assert.False(Is(print.GetProperty("calendar"), "isCut"));
    }

    [Fact]
    public async Task ASessionService_SaysForEachWeek_HowManyOfItsSessionsHaveADayInIt()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        iep = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, "Group"));
        await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, iep), "2030-03-21"));
        JsonElement[] sessions = await ItemsAsync(w.Huda, $"{IepUrl(Id(iep))}/{UrlOf(SessionServices(iep)[0], "/sessions/undated")}");
        foreach ((JsonElement session, string day) in sessions.Zip(["2030-01-15", "2030-01-17", "2030-01-20", "2030-02-05"]))
        {
            await ReadAsync(SendVersionedAsync(w.Huda, HttpMethod.Put, $"/api/v1/iep/sessions/{Id(session)}/planned-date", new { plannedDate = day }, null));
        }

        JsonElement[] rows = [.. (await PrintAsync(w.Huda, iep)).GetProperty("calendar").GetProperty("sessionServices").EnumerateArray()];

        int[][] counts = [.. rows.Select(r => r.GetProperty("sessions").EnumerateArray().Select(n => n.GetInt32()).ToArray())];
        Assert.Equal([2, 1, 0, 1, .. Enumerable.Repeat(0, 16)], counts[0]);
        Assert.Equal(Enumerable.Repeat(0, 20), counts[1]);

        // Somebody marked the one of the second week as Not held: it was planned. Those that the end of the IEP took are not counted.
        await ReadAsync(SendVersionedAsync(
            w.Mohamed, HttpMethod.Post, $"/api/v1/iep/sessions/{Id(sessions[2])}/not-held", new { reason = "StudentAbsent" }, null));
        await ReadAsync(TryCompleteAsync(w.Huda, iep));
        JsonElement ended = (await PrintAsync(w.Huda, iep)).GetProperty("calendar").GetProperty("sessionServices")[0];
        Assert.Equal([0, 1, .. Enumerable.Repeat(0, 18)], ended.GetProperty("sessions").EnumerateArray().Select(n => n.GetInt32()));
    }

    [Theory]
    [InlineData("2030-01-17", "2030-01-13")] // Thursday, the last school day of its week
    [InlineData("2030-01-18", "2030-01-20")] // Friday: the week that comes
    [InlineData("2030-01-19", "2030-01-20")]
    [InlineData("2030-01-20", "2030-01-20")]
    public async Task WeekOne_IsTheFirstThatStillHasASchoolDay(string start, string weekOne)
    {
        MoveToDate(start, 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        Assert.Equal(weekOne, Text(WeeksOf(await PrintAsync(w.Huda, iep))[0], "startDate"));
    }

    [Fact]
    public async Task TheWeek_IsThatOfTheBranch_AsItIsWhenItIsPrinted()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ActivateAsync(w, await DraftAsync(w));

        foreach ((string[] days, (string, string) first) in new (string[], (string, string))[]
        {
            (["sunday", "monday", "tuesday", "wednesday", "thursday"], ("2030-01-13", "2030-01-17")),
            (["monday", "tuesday", "wednesday", "thursday", "friday"], ("2030-01-14", "2030-01-18")),
            (["saturday", "sunday", "monday", "tuesday", "wednesday"], ("2030-01-12", "2030-01-16")),

            // A free day in the middle does not begin a week.
            (["sunday", "monday", "wednesday", "thursday"], ("2030-01-13", "2030-01-17")),
            (["monday"], ("2030-01-21", "2030-01-21")),
            (["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"], ("2030-01-13", "2030-01-19")),
        })
        {
            await SchoolWorld.SetSchoolDaysAsync(w.Huda, Riyadh, days);
            Assert.Equal(first, DaysOf(WeeksOf(await PrintAsync(w.Huda, iep))[0]));
        }
    }

    [Theory]
    [InlineData("2030-05-30", 20, 20, false)] // the Thursday of week 20
    [InlineData("2030-06-01", 20, 20, false)] // the weekend after it
    [InlineData("2030-06-02", 21, 21, false)] // the Sunday of week 21
    [InlineData("2031-12-11", 100, 100, false)]
    [InlineData("2031-12-14", 100, 100, true)]
    [InlineData("9999-12-31", 100, 100, true)]
    public async Task ALongerIep_GoesOnAfterWeek20_UpToAHundred(string end, int weeks, int inIep, bool isCut)
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        JsonElement iep = await ReadAsync(TryActivateAsync(w.Huda, await ReadyAsync(w, await DraftAsync(w)), end));

        JsonElement print = await PrintAsync(w.Huda, iep);

        Assert.Equal((weeks, inIep, isCut),
            (WeeksOf(print).Length, WeeksOf(print).Count(k => Is(k, "isInIep")), Is(print.GetProperty("calendar"), "isCut")));
    }

    private static Task<JsonElement> PrintAsync(HttpClient client, JsonElement iep) => GetAsync(client, $"{IepUrl(Id(iep))}/print");

    private static JsonElement[] WeeksOf(JsonElement print) => [.. print.GetProperty("calendar").GetProperty("weeks").EnumerateArray()];

    private static (string?, string?) DaysOf(JsonElement week) => (Text(week, "startDate"), Text(week, "endDate"));

    private static (string?, int?, int?)[] RowsOf(JsonElement print, string rows) =>
        [.. print.GetProperty("calendar").GetProperty(rows).EnumerateArray().Select(r => (Text(r.GetProperty("name"), "en"), Number(r, "firstWeek"), Number(r, "lastWeek")))];
}
