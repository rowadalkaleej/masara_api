using System.Text.Json;
using BuildingBlocks.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 102: the Draft of a progress report that the system prepares after the end of a term. The tests move the clock. Salem's Active IEP
/// runs from 15 to 28 January 2030, and the first term ends on the 20th, unless a test says otherwise.</summary>
public sealed class TermReportTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string TermReportsJob = "iep.term-reports";
    private const string LastDay = "2030-01-20";

    [Fact]
    public async Task TheDayAfterATermEnds_ADraftOfItWaitsForTheSupervisors_AndTheGuardiansGetItOnlyOnceItIsPublished()
    {
        using Recording r = await InTheYearAsync(LastDay);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await RunOnAsync(LastDay, 23);
        Assert.Empty(await DraftsAsync());

        // 01:00 in Riyadh, when it is still the 20th in UTC. The year was closed meanwhile.
        await Factory.ExecuteAsync("update education.academic_years set \"Status\" = 2 where \"NameEn\" = 'Year'");
        await RunOnAsync("2030-01-21", 1);

        JsonElement waiting = Assert.Single(await DraftsAsync());
        JsonElement term = waiting.GetProperty("term");
        Assert.Equal(("Term", "T1", "Year", 1),
            (Text(waiting, "kind"), Text(term.GetProperty("name"), "en"), Text(term.GetProperty("academicYear"), "en"), Number(waiting, "versionNumber")));
        Assert.Equal((Today, LastDay), (Text(waiting, "firstDay"), Text(waiting, "lastDay")));
        using HttpClient huda = await LaterAsync("huda");
        using HttpClient mohamed = await MohamedAsync();
        using HttpClient father = await FatherAsync();
        JsonElement draft = await ReadDraftAsync(huda, waiting);
        Assert.Equal(("Draft", true), (Text(draft, "status"), IsNull(draft.GetProperty("created"), "by")));
        JsonElement line = (await HistoryAsync(mohamed, r.Iep))[0];
        Assert.Equal(("ReportPrepared", true), (Text(line, "kind"), IsNull(line, "by")));
        Assert.Empty(await ToldAsync(father, PublishedKey));
        Assert.Empty(await ListAsync(father, MyReports(r.World.Student)));

        // It is like one that a Supervisor made.
        await ReadAsync(TryNoteAsync(mohamed, draft, Own(r.Iep, Looks), "ملاحظة"));
        await ReadAsync(TryPublishAsync(huda, await ReadAsync(TryCommentAsync(huda, draft, Letter))));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, PublishedKey));
        JsonElement read = await GetAsync(father, MyReport(r.World.Student, draft));
        Assert.Equal(("Term", "T1"), (Text(read, "kind"), Text(read.GetProperty("term").GetProperty("name"), "en")));
        await RunOnAsync("2030-01-22", 10);
        Assert.Empty(await DraftsAsync());
    }

    [Fact]
    public async Task ItIsPreparedOnce_AlsoWhenTwoRunsMeet_AndNotAgainAfterItWasDiscarded()
    {
        using Recording r = await InTheYearAsync(LastDay);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        MoveToDate("2030-01-21", 10);

        await Task.WhenAll(OneRunAsync(), OneRunAsync());

        JsonElement waiting = Assert.Single(await DraftsAsync());
        using HttpClient huda = await LaterAsync("huda");
        await ReadAsync(TryDiscardAsync(huda, await ReadDraftAsync(huda, waiting), "لا داعي."));
        await RunOnAsync("2030-01-22", 10);
        Assert.Empty(await DraftsAsync());

        async Task OneRunAsync()
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == TermReportsJob).RunAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("2030-02-03", 1)]
    [InlineData("2030-02-04", 0)] // the 15th day
    public async Task WithoutACompleteSession_ThereIsNone_UntilOneIsEnteredWithinFourteenDays(string enteredOn, int prepared)
    {
        using Recording r = await InTheYearAsync(LastDay);
        await RunOnAsync("2030-01-21", 10);
        Assert.Empty(await DraftsAsync());

        MoveToDate(enteredOn, 9);
        using HttpClient mohamed = await MohamedAsync();
        await HoldEachAsync(mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await RunOnAsync(enteredOn, 10);

        Assert.Equal(prepared, (await DraftsAsync()).Length);
    }

    [Fact]
    public async Task ThePeriod_StartsWithTheTerm_WhenTheIepIsOlder_AndASessionOfAnotherTermIsNotEnough()
    {
        using Recording r = await InTheYearAsync(Wednesday, ("T2", Thursday, "2030-01-22"));
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await RunOnAsync("2030-01-23", 10);
        Assert.Equal("T1", TermIn(Assert.Single(await DraftsAsync())));

        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], RecordOf(NextSunday, 45, null, null, Score(Own(r.Iep, Looks), 7))));
        await RunOnAsync("2030-01-23", 11);

        JsonElement second = (await DraftsAsync()).Single(d => TermIn(d) == "T2");
        Assert.Equal((Thursday, "2030-01-22"), (Text(second, "firstDay"), Text(second, "lastDay")));

        static string? TermIn(JsonElement draft) => Text(draft.GetProperty("term").GetProperty("name"), "en");
    }

    /// <summary>The IEP ends on the 28th, and a session can be held until 4 February.</summary>
    [Fact]
    public async Task ASessionOfTheGracePeriod_CountsInTheReport_AndForDataThatChanged()
    {
        using Recording r = await InTheYearAsync("2030-01-31");
        MoveToDate("2030-01-30", 10);
        using (HttpClient mohamed = await MohamedAsync())
        {
            await HoldOnAsync(mohamed, r, 0, "2030-01-30");
        }

        await RunOnAsync("2030-02-01", 10);

        JsonElement waiting = Assert.Single(await DraftsAsync());
        Assert.Equal((Today, "2030-01-31"), (Text(waiting, "firstDay"), Text(waiting, "lastDay")));
        using HttpClient huda = await LaterAsync("huda");
        JsonElement draft = await ReadAsync(TryCommentAsync(huda, await ReadDraftAsync(huda, waiting), Letter));
        Assert.False(Is(await ReadAsync(TryPublishAsync(huda, draft)), "dataChanged"));
        using HttpClient later = await MohamedAsync();
        await HoldOnAsync(later, r, 1, "2030-01-29");
        Assert.True(Is(await GetAsync(huda, ReportUrl(draft)), "dataChanged"));

        static async Task HoldOnAsync(HttpClient client, Recording r, int index, string day)
        {
            await ReadAsync(TryStartAsync(client, r.Sessions[index]));
            await ReadAsync(TrySignSessionAsync(client, r.Sessions[index], RecordOf(day, 45, null, null, Score(Own(r.Iep, Looks), 7))));
        }
    }

    /// <summary>Without a grace period the IEP is over in the same moment as the term, and can be Completed first.</summary>
    [Fact]
    public async Task AnIepThatEndsWithTheTerm_GetsItsTermReport_AlsoWhenItWasCompletedFirst()
    {
        using Recording r = await InTheYearAsync(End);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "settings", SettingsWith(r.Iep, s => s["graceDays"] = 0)));

        MoveToDate("2030-01-29", 1);
        await RunCompletionsAsync();
        Assert.Equal(["Final"], await KindsAsync());
        await RunJobAsync(TermReportsJob);

        Assert.Equal(["Final", "Term"], await KindsAsync());
        await RunJobAsync(TermReportsJob);
        Assert.Equal(["Final", "Term"], await KindsAsync());
    }

    [Theory]
    [InlineData("2030-01-19", false, "Final")]
    [InlineData(LastDay, false, "Final Term")]
    [InlineData(LastDay, true, "")]
    public async Task AnIepThatWasActiveOnTheLastDayOfTheTerm_Counts_ButNotOneThatEndedBefore_OrWasCancelled(string endedOn, bool isCancelled, string kinds)
    {
        using Recording r = await InTheYearAsync(LastDay);
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        MoveToDate(endedOn, 10);
        using (HttpClient huda = await LaterAsync("huda"))
        {
            await ReadAsync(isCancelled ? TryCancelIepAsync(huda, r.Iep) : TryEndAnywayAsync(huda, r.Iep));
        }

        await RunOnAsync("2030-01-21", 10);

        Assert.Equal(kinds, string.Join(' ', await KindsAsync()));
    }

    private async Task<string[]> KindsAsync() => [.. (await DraftsAsync()).Select(d => Text(d, "kind")!).Order(StringComparer.Ordinal)];

    private async Task<Recording> InTheYearAsync(string firstTermEnds, params (string Name, string Start, string End)[] more)
    {
        Recording r = await RecordingAsync();
        await YearAsync(r.World, "2029-09-01", "2030-06-20", [("T1", "2029-09-01", firstTermEnds), .. more]);
        return r;
    }

    private async Task RunOnAsync(string date, int hour)
    {
        MoveToDate(date, hour);
        await RunJobAsync(TermReportsJob);
    }

    private async Task<JsonElement[]> DraftsAsync()
    {
        using HttpClient huda = await LaterAsync("huda");
        return await ListAsync(huda, ToPublish);
    }
}
