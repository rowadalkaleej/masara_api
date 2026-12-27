using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 82: the start and end date of an IEP, on the clock of the branch, and what an empty date on a service means.
/// Each test runs on 15 January 2030 in Riyadh, unless it says otherwise.</summary>
public sealed class IepDatesTests(ApiFactory factory) : IepServiceTestBase(factory)
{
    private const string Years = "/api/v1/education/academic-years";

    [Fact]
    public async Task OnTheStandardTemplate_ItEndsWithTheAcademicYear_AndStartsOnTheDayItIsInTheBranch()
    {
        // 01:00 in Riyadh, when it is still the 14th in UTC.
        MoveToDate("2030-01-15", 1);
        using SectionWorld w = await SectionWorldAsync();
        await YearAsync(w, "2029-09-01", "2030-06-20", ("T1", "2029-09-01", "2029-12-20"), ("T2", "2030-01-05", "2030-03-28"), ("T3", "2030-04-07", "2030-06-20"));
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        JsonElement before = await ActivationAsync(w.Huda, iep);
        Assert.Equal(("2030-01-15", "2030-06-20"), (Text(before, "startDate"), Text(before, "endDate")));

        // The first term is over.
        Assert.Equal([("T2", "2030-03-28"), ("T3", "2030-06-20")],
            before.GetProperty("termEnds").EnumerateArray().Select(t => (Text(t, "nameEn"), Text(t, "endDate"))));

        JsonElement active = await ReadAsync(TryActivateAsync(w.Huda, iep));
        Assert.Equal(("2030-01-15", "2030-06-20"), (Text(active, "startDate"), Text(active, "endDate")));
    }

    [Theory]
    [InlineData("2030-03-28")] // the end of a term
    [InlineData("2030-02-10")]
    [InlineData("2031-12-31")] // after the academic year
    public async Task ASupervisorChoosesAnotherEndDate(string endDate)
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        await YearAsync(w, "2029-09-01", "2030-06-20", ("T2", "2030-01-05", "2030-03-28"));
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));

        Assert.Equal(endDate, Text(await ReadAsync(TryActivateAsync(w.Huda, iep, endDate)), "endDate"));
    }

    [Fact]
    public async Task ALengthInMonths_CountsFromTheStart_WhateverTheAcademicYear()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        await YearAsync(w, "2029-09-01", "2030-06-20");

        // KIDS is for 6 months, and requires the family role.
        Guid kids = await TemplateAsync(w, "KIDS");
        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        await ReadAsync(TryPutAsync(w.Huda, iep, "template", new { templateId = kids }));
        Assert.Equal("2030-07-14", Text(await ActivationAsync(w.Huda, iep), "endDate"));
        await ReadAsync(TryPostAsync(w.Huda, iep, "family-role/practices",
            new { objectiveId = Id(Own(iep, "Counts to ten")), instruction = new { en = "Count the stairs" } }));

        Assert.Equal("2030-07-14", Text(await ReadAsync(TryActivateAsync(w.Huda, iep)), "endDate"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutACurrentAcademicYear_OrWhenItIsOver_TheRequestNamesTheEndDate(bool over)
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        if (over)
        {
            await YearAsync(w, "2029-01-01", "2030-01-14", ("T1", "2029-01-01", "2030-01-14"));
        }

        JsonElement iep = await ReadyAsync(w, await DraftAsync(w));
        JsonElement before = await ActivationAsync(w.Huda, iep);
        Assert.True(IsNull(before, "endDate"));
        Assert.Empty(before.GetProperty("termEnds").EnumerateArray());

        await AssertInvalidAsync(TryActivateAsync(w.Huda, iep), "endDate");
        await AssertInvalidAsync(TryActivateAsync(w.Huda, iep, "2030-01-14"), "endDate");
        Assert.Equal("Draft", Text(await OnlyIepAsync(w.Huda, w.Student), "status"));
        Assert.Equal("2030-05-01", Text(await ReadAsync(TryActivateAsync(w.Huda, iep, "2030-05-01")), "endDate"));
    }

    [Fact]
    public async Task AnEmptyDateOfAService_GoesOnMeaningThatOfTheIep_AndDaysOutsideItDoNotCount()
    {
        MoveToDate("2030-01-15", 10);
        using SectionWorld w = await SectionWorldAsync();
        Guid speech = await ServiceAsync(w, "SPEECH");
        JsonElement iep = await DraftAsync(w);

        // Two sessions a week each: without dates, from before the start to within the IEP, wholly after it, and with a total by hand.
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-01-01", endDate: "2030-01-21"));
        await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId, startDate: "2030-02-10", endDate: "2030-03-10"));
        JsonElement read = await AddSessionAsync(w.Huda, iep, Session(speech, w.MohamedId));
        read = await ReadAsync(TryPutAsync(w.Huda, iep, UrlOf(SessionServices(read)[3], "/total"), new { totalSessions = 5 }));
        Assert.Equal([null, 6, 10, 5], SessionServices(read).Select(s => Number(s, "totalSessions")));
        await ReadyAsync(w, iep);

        // For 14 days.
        read = await ReadAsync(TryActivateAsync(w.Huda, iep, "2030-01-28"));

        Assert.Equal([4, 2, 0, 5], SessionServices(read).Select(s => Number(s, "totalSessions")));

        // Nothing was filled in, and what somebody wrote stays.
        Assert.Equal([(null, null), ("2030-01-01", "2030-01-21"), ("2030-02-10", "2030-03-10"), (null, null)],
            SessionServices(read).Select(s => (Text(s, "startDate"), Text(s, "endDate"))));
    }

    /// <summary>The current academic year of every branch.</summary>
    private static async Task YearAsync(SectionWorld w, string startDate, string endDate, params (string Name, string Start, string End)[] terms)
    {
        Guid year = Id(await SendAsync(w.Ahmed, HttpMethod.Post, Years, new { nameAr = "العام", nameEn = "Year", startDate, endDate }, HttpStatusCode.Created));
        foreach ((string name, string start, string end) in terms)
        {
            await SendAsync(w.Ahmed, HttpMethod.Post, $"{Years}/{year}/terms", new { nameAr = name, nameEn = name, startDate = start, endDate = end }, HttpStatusCode.OK);
        }

        await SendAsync(w.Ahmed, HttpMethod.Post, $"{Years}/{year}/activate", new { }, HttpStatusCode.OK);
    }
}
