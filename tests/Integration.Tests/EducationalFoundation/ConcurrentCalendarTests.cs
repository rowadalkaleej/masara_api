using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Changes of one academic year and its terms at the same moment, for example from two tabs: the second is decided on
/// what the first one saved, and is told the real reason when it is refused.</summary>
public sealed class ConcurrentCalendarTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Years = "/api/v1/education/academic-years";
    private const string Terms = "/api/v1/education/terms";

    private const string Purpose = "education.academic_year";
    private const string Conflict = "common.concurrency_conflict";

    /// <summary>Before there was a lock, 5 to 9 of 100 pairs got another reason. So a few pairs would seldom show it.</summary>
    private const int Pairs = 40;

    [Fact]
    public async Task OverlappingTerms_AddedAtOnce_GiveOneTerm_AndTheOtherIsRefusedForTheOverlap()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);

        for (int pair = 0; pair < Pairs; pair++)
        {
            HttpResponseMessage[] responses = await Task.WhenAll(
                AddAsync(ahmed, year, "First", "2027-01-10", "2027-01-12"), AddAsync(ahmed, year, "Second", "2027-01-12", "2027-01-14"));

            Guid saved = await OneSavedOneOverlapsAsync(responses);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"{Terms}/{saved}", null, HttpStatusCode.NoContent);
        }
    }

    [Fact]
    public async Task Terms_ChangedAtOnceToOverlap_GiveOneChange_AndTheOtherIsRefusedForTheOverlap()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        Guid first = await SavedAsync(AddAsync(ahmed, year, "First", "2026-09-01", "2026-09-02"));
        Guid second = await SavedAsync(AddAsync(ahmed, year, "Second", "2027-05-01", "2027-05-02"));

        for (int pair = 0; pair < Pairs; pair++)
        {
            HttpResponseMessage[] responses = await Task.WhenAll(
                ChangeAsync(ahmed, first, "First", "2027-01-10", "2027-01-12"), ChangeAsync(ahmed, second, "Second", "2027-01-12", "2027-01-14"));

            await OneSavedOneOverlapsAsync(responses);
            await SavedAsync(ChangeAsync(ahmed, first, "First", "2026-09-01", "2026-09-02"));
            await SavedAsync(ChangeAsync(ahmed, second, "Second", "2027-05-01", "2027-05-02"));
        }
    }

    [Fact]
    public async Task TermsWithoutASequence_AddedAtOnce_GetOneEach()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => AddAsync(ahmed, year, "First", "2027-01-10", "2027-01-12"),
            () => AddAsync(ahmed, year, "Second", "2027-01-13", "2027-01-14"));

        foreach (HttpResponseMessage response in responses)
        {
            await SavedAsync(Task.FromResult(response));
        }

        Assert.Equal([1, 2], (await YearOfAsync(ahmed, year)).GetProperty("terms").EnumerateArray().Select(t => t.GetProperty("sequence").GetInt32()));
    }

    // ---------------------------------------------------------------- what the version check refused before the lock

    [Fact]
    public async Task ATermChangedTwiceAtOnce_FromOneVersion_IsChangedOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        JsonElement term = await (await AddAsync(ahmed, year, "Term", "2027-01-10", "2027-01-12")).ReadAsync<JsonElement>();
        uint version = term.GetProperty("version").GetUInt32();

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => ChangeAsync(ahmed, Id(term), "First", "2027-01-10", "2027-01-12", version),
            () => ChangeAsync(ahmed, Id(term), "Second", "2027-01-10", "2027-01-12", version));

        await SavedAsync(Task.FromResult(responses[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(responses[1]));
        Assert.Equal("First", NameOf(OnlyTermOf(await YearOfAsync(ahmed, year))));
    }

    [Fact]
    public async Task ATermChangedTwiceAtOnce_WithoutAVersion_KeepsWhatTheSecondDoesNotSay()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        Guid term = await SavedAsync(AddAsync(ahmed, year, "Term", "2027-01-10", "2027-01-12"));

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => ChangeAsync(ahmed, term, "First", "2027-01-10", "2027-01-12", status: "Active"),
            () => ChangeAsync(ahmed, term, "Second", "2027-01-10", "2027-01-12"));

        await SavedAsync(Task.FromResult(responses[0]));
        await SavedAsync(Task.FromResult(responses[1]));
        JsonElement saved = OnlyTermOf(await YearOfAsync(ahmed, year));
        Assert.Equal(("Second", "Active"), (NameOf(saved), saved.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task ATermDeletedWhileItsChangeWaits_IsNotFound()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        Guid term = await SavedAsync(AddAsync(ahmed, year, "Term", "2027-01-10", "2027-01-12"));

        HttpResponseMessage changed = await Factory.SendWhileAnotherCommitsAsync(
            "select pg_advisory_xact_lock(@key); delete from education.academic_terms where \"Id\" = @term",
            [("key", AdvisoryLocks.Key(Purpose, year)), ("term", term)],
            () => ChangeAsync(ahmed, term, "Changed", "2027-01-10", "2027-01-12"));

        await AssertRefusedAsync(HttpStatusCode.NotFound, "education.terms.not_found", Task.FromResult(changed));
    }

    // ---------------------------------------------------------------- the year of the term

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATermSavedWhileItsYearIsArchived_IsRefused(bool change)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        Guid term = await SavedAsync(AddAsync(ahmed, year, "Term", "2027-01-10", "2027-01-12"));
        await StatusAsync(ahmed, year, "activate");
        await StatusAsync(ahmed, year, "complete");

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => StatusAsync(ahmed, year, "archive"),
            () => change
                ? ChangeAsync(ahmed, term, "Changed", "2027-01-10", "2027-01-12")
                : AddAsync(ahmed, year, "Second", "2027-02-10", "2027-02-12"));

        await SavedAsync(Task.FromResult(responses[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.academic_years.archived", Task.FromResult(responses[1]));
        Assert.Equal("Term", NameOf(OnlyTermOf(await YearOfAsync(ahmed, year))));
    }

    [Fact]
    public async Task ATermAddedWhileItsYearGetsShorter_IsRefusedWhenItFallsOutside()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => ChangeYearAsync(ahmed, year, "2027-01-31"),
            () => AddAsync(ahmed, year, "Term", "2027-02-10", "2027-02-12"));

        await SavedAsync(Task.FromResult(responses[0]));
        Assert.Equal(HttpStatusCode.BadRequest, responses[1].StatusCode);
        Assert.Contains("education.terms.outside_year", await responses[1].Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AYearMadeShorterWhileATermIsAdded_IsRefusedWhenTheTermFallsOutside()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => AddAsync(ahmed, year, "Term", "2027-02-10", "2027-02-12"),
            () => ChangeYearAsync(ahmed, year, "2027-01-31"));

        await SavedAsync(Task.FromResult(responses[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.academic_years.terms_outside", Task.FromResult(responses[1]));
    }

    [Fact]
    public async Task AYearChangedTwiceAtOnce_FromOneVersion_IsChangedOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        uint version = (await YearOfAsync(ahmed, year)).GetProperty("version").GetUInt32();

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => ChangeYearAsync(ahmed, year, "2027-06-10", version),
            () => ChangeYearAsync(ahmed, year, "2027-06-15", version));

        await SavedAsync(Task.FromResult(responses[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(responses[1]));
        Assert.Equal("2027-06-10", (await YearOfAsync(ahmed, year)).GetProperty("endDate").GetString());
    }

    [Fact]
    public async Task AYearChangedWhileItIsArchived_IsRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        await StatusAsync(ahmed, year, "activate");
        await StatusAsync(ahmed, year, "complete");

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => StatusAsync(ahmed, year, "archive"),
            () => ChangeYearAsync(ahmed, year, "2027-06-10"));

        await SavedAsync(Task.FromResult(responses[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.academic_years.archived", Task.FromResult(responses[1]));
    }

    [Fact]
    public async Task AYearArchivedWhileItIsReopened_StaysOpen()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await YearAsync(ahmed);
        await StatusAsync(ahmed, year, "activate");
        await StatusAsync(ahmed, year, "complete");

        HttpResponseMessage[] responses = await SendInTurnAsync(year,
            () => StatusAsync(ahmed, year, "activate"),
            () => StatusAsync(ahmed, year, "archive"));

        await SavedAsync(Task.FromResult(responses[0]));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.academic_years.status_invalid", Task.FromResult(responses[1]));
        Assert.Equal("Active", (await YearOfAsync(ahmed, year)).GetProperty("status").GetString());
    }

    /// <summary>Sends the requests while somebody else holds the year, each once those before it wait, and then lets them all
    /// go: they get the year in that order.</summary>
    private async Task<HttpResponseMessage[]> SendInTurnAsync(Guid year, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using DbContext holder = new(new DbContextOptionsBuilder().UseNpgsql(Factory.ConnectionString).Options);
        await using IDbContextTransaction holding = await holder.Database.BeginTransactionAsync();
        await holder.Database.LockAsync(Purpose, year, CancellationToken.None);

        List<Task<HttpResponseMessage>> sending = [];
        foreach (Func<Task<HttpResponseMessage>> send in requests)
        {
            sending.Add(send());
            for (int i = 0; await Factory.ScalarAsync<long>(
                "select count(*) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'") < sending.Count; i++)
            {
                Assert.True(i < 200 && !sending[^1].IsCompleted, "The request did not wait for the year.");
                await Task.Delay(50);
            }
        }

        await holding.CommitAsync();
        return await Task.WhenAll(sending);
    }

    private static Task<HttpResponseMessage> StatusAsync(HttpClient client, Guid year, string action) =>
        client.PostAsync(TestApi.Url($"{Years}/{year}/{action}"), null);

    private static Task<HttpResponseMessage> ChangeYearAsync(HttpClient client, Guid year, string endDate, uint? version = null) =>
        PutAsync(client, $"{Years}/{year}", new { nameAr = "2026/2027", nameEn = "2026/2027", startDate = "2026-08-30", endDate }, version);

    private static async Task<JsonElement> YearOfAsync(HttpClient client, Guid year) =>
        await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Years}/{year}", null, HttpStatusCode.OK);

    private static JsonElement OnlyTermOf(JsonElement year) => Assert.Single(year.GetProperty("terms").EnumerateArray());

    private static string? NameOf(JsonElement of) => of.GetProperty("nameEn").GetString();

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, string url, object body, uint? version)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url(url)) { Content = JsonContent.Create(body) };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await client.SendAsync(request);
    }

    private static async Task<Guid> YearAsync(HttpClient client) => Id(await SchoolWorld.SendAsync(client, HttpMethod.Post, Years,
        new { nameAr = "2026/2027", nameEn = "2026/2027", startDate = "2026-08-30", endDate = "2027-06-20" }, HttpStatusCode.Created));

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, Guid year, string name, string startDate, string endDate) =>
        client.PostAsJsonAsync(TestApi.Url($"{Years}/{year}/terms"), new { nameAr = name, nameEn = name, startDate, endDate });

    private static Task<HttpResponseMessage> ChangeAsync(
        HttpClient client, Guid term, string name, string startDate, string endDate, uint? version = null, string? status = null) =>
        PutAsync(client, $"{Terms}/{term}", new { nameAr = name, nameEn = name, startDate, endDate, status }, version);

    /// <returns>The id of the one that was saved.</returns>
    private static async Task<Guid> OneSavedOneOverlapsAsync(HttpResponseMessage[] responses)
    {
        HttpResponseMessage saved = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.overlap", Task.FromResult(responses.Single(r => r != saved)));
        return await SavedAsync(Task.FromResult(saved));
    }

    private static async Task<Guid> SavedAsync(Task<HttpResponseMessage> request)
    {
        HttpResponseMessage response = await request;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return Id(await response.ReadAsync<JsonElement>());
    }

    private static Guid Id(JsonElement of) => of.GetProperty("id").GetGuid();
}
