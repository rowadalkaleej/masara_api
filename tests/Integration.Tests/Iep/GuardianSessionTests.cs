using System.Net;
using System.Text.Json;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 91: which sessions a guardian reads, who decides that, and when they are told. <see cref="GuardianIepTests"/> has the fields of
/// the answer.</summary>
public sealed class GuardianSessionTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    private const string Part = "SessionDetailsAndNotes";
    private const string NewsKey = "iep.news_to_read";

    [Fact]
    public async Task TheyAreOff_UntilASupervisorTurnsThemOnForTheIep_AndNothingSaysSo()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        string none = (await PageAsync(guardian, r)).GetRawText();
        await CompleteAsync(r, 0);
        await AssertOnlySupervisorsAsync(r.World, r.Iep, (HttpMethod.Put, "guardian-view", new { guardianSees = new[] { Part } }));

        // Off, it reads as if there were none.
        Assert.Equal(none, (await PageAsync(guardian, r)).GetRawText());
        Assert.False(Is(await ReadSessionAsync(r.Mohamed, r.Sessions[0]), "isReadByGuardian"));

        await ShowAsync(r);
        Assert.Equal(1, Number(await PageAsync(guardian, r), "totalCount"));
        Assert.True(Is(await ReadSessionAsync(r.Mohamed, r.Sessions[0]), "isReadByGuardian"));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view", new { guardianSees = GoalsAndServices }));
        Assert.Equal(none, (await PageAsync(guardian, r)).GetRawText());
    }

    [Fact]
    public async Task TheyReadWhatTookPlaceAndWhatDidNot_AndNoOtherStatus_NorWhatIsForTheStaff()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ShowAsync(r);
        await ReadAsync(TryTotalAsync(r.Huda, r.Iep, r.Service, 7));
        JsonElement[] sessions = await SessionsOfAsync(r.Huda, r.Iep, r.Service);
        await PlanAsync(r.Huda, r.Iep, r.Service, (2, Wednesday), (5, Thursday));
        await ReadAsync(TrySubstituteAsync(r.Huda, sessions[0], r.RamiId));
        await ReadAsync(TryStartAsync(r.Rami, sessions[0]));
        await ReadAsync(TrySignSessionAsync(r.Rami, sessions[0], RecordOf(
            Today, 40, "لعب معنا", "SECRET-NOTE", Percent(Own(r.Iep, Answers), 2, 3, "Verbal"), Score(Own(r.Iep, Looks), 7, "SECRET-RESULT"))));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, sessions[1], "Other", "SECRET-REASON"));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, sessions[2], "StudentAbsent"));

        // A Draft, an Incomplete one and those that are Planned.
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[3]));
        await ReadAsync(TryRecordAsync(r.Mohamed, sessions[3], RecordOf(Today, 45, "SECRET-DRAFT", null, Score(Own(r.Iep, Looks), 1))));
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[5]));
        await ReadAsync(TrySignSessionAsync(r.Mohamed, sessions[5], RecordOf(Today, null, "SECRET-INCOMPLETE", null), finishLater: true));

        JsonElement page = await PageAsync(guardian, r);

        // The newest first, by the day of each. The one without a day stands on the day on which somebody said that it was not held.
        JsonElement[] items = ItemsIn(page);
        Assert.Equal(3, Number(page, "totalCount"));
        Assert.Equal([("NotHeld", null, Wednesday, "Other"), ("NotHeld", null, null, "StudentAbsent"), ("Complete", Today, null, null)],
            items.Select(i => (Text(i, "status"), Text(i, "heldDate"), Text(i, "plannedDate"), Text(i, "notHeldReason"))));
        JsonElement held = items[2];
        Assert.Equal(("Entry SPEECH", "rami", 40, "لعب معنا"),
            (Text(held.GetProperty("service"), "en"), Text(held.GetProperty("heldBy"), "fullName"), Number(held, "actualMinutes"), Text(held, "sessionNote")));
        Assert.Equal([(Answers, null, 66.67m, "Verbal"), (Looks, 7, null, null)], held.GetProperty("results").EnumerateArray()
            .OrderBy(x => Text(x.GetProperty("objective"), "en"), StringComparer.Ordinal)
            .Select(x => (Text(x.GetProperty("objective"), "en")!, Number(x, "score"), NumberOf(x, "percentage"), Text(x, "helpGiven"))));
        Assert.All(["SECRET", "Draft", "Incomplete", "Planned", r.RamiId.ToString()],
            hidden => Assert.DoesNotContain(hidden, page.GetRawText(), StringComparison.Ordinal));

        // A change is only there by what counts now, and one that waits not at all.
        JsonElement proposed = await ReadAsync(TryChangeSessionAsync(r.Rami, sessions[0], RecordOf(Today, 41, "لعب معنا", "SECRET-NOTE")));
        Assert.Equal(page.GetRawText(), (await PageAsync(guardian, r)).GetRawText());
        await ReadAsync(TryAcceptAsync(r.Huda, sessions[0], ChangesIn(proposed)[0]));
        Assert.Equal(41, Number(ItemsIn(await PageAsync(guardian, r))[2], "actualMinutes"));

        // What the end of the IEP took is not there, and the rest stays, in pages.
        await ReadAsync(TryEndAnywayAsync(r.Huda, r.Iep));
        Assert.Equal(3, Number(await PageAsync(guardian, r), "totalCount"));
        JsonElement second = await PageAsync(guardian, r, "?page=2&pageSize=2");
        Assert.Equal((3, "Complete"), (Number(second, "totalCount"), Text(Assert.Single(ItemsIn(second)), "status")));
        Assert.Empty(ItemsIn(await PageAsync(guardian, r, "?page=9")));
    }

    [Fact]
    public async Task ASupervisorHidesOneSession_AndShowsItAgain_AlsoOnceTheIepEnded()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ShowAsync(r);
        JsonElement complete = await CompleteAsync(r, 0);
        await CompleteAsync(r, 1);
        Assert.False(Is(complete, "isHiddenFromGuardian") || Is(complete, "canSetGuardianView"));
        foreach (HttpClient reader in new[] { r.Mohamed, r.Rami, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, IepSupervisorOnly, TryHideSessionAsync(reader, complete, true));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryHideSessionAsync(r.World.Omar, complete, true));
        await AssertRefusedAsync(HttpStatusCode.NotFound, SessionNotFound, TryHideSessionAsync(guardian, complete, true));
        await AssertInvalidAsync(TryHideSessionAsync(r.Huda, complete, null), "isHidden");
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, TryHideSessionAsync(r.Huda, complete, true, Version(complete) + 1));

        JsonElement hidden = await ReadAsync(TryHideSessionAsync(r.Huda, complete, true, Version(complete)));

        Assert.Equal((true, false, true), (Is(hidden, "isHiddenFromGuardian"), Is(hidden, "isReadByGuardian"), Is(hidden, "canSetGuardianView")));
        Assert.Equal(1, Number(await PageAsync(guardian, r), "totalCount"));
        JsonElement line = (await HistoryAsync(r.Huda, r.Iep))[0];
        Assert.Equal("SessionGuardianViewChanged", Text(line, "kind"));
        Assert.Equal([("sessionShown", "true", "false")], ChangesOf(line));

        // The same again is no change. One that is still Planned can be hidden before it is held.
        int lines = (await HistoryAsync(r.Huda, r.Iep)).Length;
        await ReadAsync(TryHideSessionAsync(r.World.Layla, complete, true));
        Assert.Equal(lines, (await HistoryAsync(r.Huda, r.Iep)).Length);
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[2], true));
        await CompleteAsync(r, 2);
        Assert.Equal(1, Number(await PageAsync(guardian, r), "totalCount"));

        // A Completed IEP allows it like the parts, and nothing else.
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        Assert.True(Is(await ReadSessionAsync(r.Huda, complete), "canSetGuardianView"));
        await ReadAsync(TryHideSessionAsync(r.Huda, complete, false));
        Assert.Equal(2, Number(await PageAsync(guardian, r), "totalCount"));
    }

    [Fact]
    public async Task ACancelledIep_HasNoSessionsForThem_UntilASupervisorShowsIt()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ShowAsync(r);
        await CompleteAsync(r, 0);
        await ReadAsync(TryCancelIepAsync(r.Huda, r.Iep));

        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, guardian.GetAsync(TestApi.Url(UrlOf(r))));
        Assert.False(Is(await ReadSessionAsync(r.Huda, r.Sessions[0]), "isReadByGuardian"));

        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view/cancelled", new { isShown = true }));
        Assert.Equal("Complete", Text(Assert.Single(ItemsIn(await PageAsync(guardian, r))), "status"));
    }

    [Fact]
    public async Task OnlyTheGuardianOfTheChild_ReadsThem_AndOnlyOfAnIepThatTheySee()
    {
        using Recording r = await RecordingAsync();
        await RegisterAsync(r.World.Ahmed, Riyadh, "1800000002");
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        using HttpClient other = await GuardianAsync("0580000002");
        await ShowAsync(r);

        foreach (HttpClient stranger in new[] { other, r.Huda, r.World.Layla, r.Mohamed, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, StudentIepsNotFound, stranger.GetAsync(TestApi.Url(UrlOf(r))));
        }

        // One with nothing confirmed is like one that is not there.
        string url = $"/api/v1/iep/my-children/{r.World.Student}/ieps/{Guid.CreateVersion7()}/sessions";
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, guardian.GetAsync(TestApi.Url(url)));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view", new { guardianSees = Array.Empty<string>() }));
        await AssertRefusedAsync(HttpStatusCode.NotFound, IepNotFound, guardian.GetAsync(TestApi.Url(UrlOf(r))));
    }

    [Fact]
    public async Task TheyComeByTerm_AsThePageDoes()
    {
        using Recording r = await RecordingAsync();
        await YearAsync(r.World, "2029-09-01", "2030-06-30", ("T2", "2030-01-05", "2030-01-19"), ("T3", "2030-01-20", "2030-06-20"));
        await ShowAsync(r);
        await CompleteAsync(r, 0);
        MoveToDate("2030-01-21", 10);
        using HttpClient mohamed = await MohamedAsync();
        await ReadAsync(TryStartAsync(mohamed, r.Sessions[1]));
        await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[1], RecordOf("2030-01-21", 45, null, null, Score(Own(r.Iep, Looks), 5))));

        // Without a day it belongs to the day on which it was said.
        await ReadAsync(TryNotHeldAsync(mohamed, r.Sessions[2]));
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement[] terms = [.. (await GetAsync(guardian, $"/api/v1/iep/my-children/{r.World.Student}/ieps")).GetProperty("terms").EnumerateArray()];
        Assert.Equal(["T3", "T2"], terms.Select(t => Text(t, "nameEn")));

        Assert.Equal([("NotHeld", null), ("Complete", "2030-01-21")], DaysIn(await PageAsync(guardian, r)));
        Assert.Equal([("Complete", Today)], DaysIn(await PageAsync(guardian, r, $"?termId={Id(terms[1])}")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "iep.guardian_terms.not_found",
            guardian.GetAsync(TestApi.Url($"{UrlOf(r)}?termId={Guid.CreateVersion7()}")));

        static IEnumerable<(string?, string?)> DaysIn(JsonElement page) => ItemsIn(page).Select(i => (Text(i, "status"), Text(i, "heldDate")));
    }

    /// <summary>Its planned day is in the next term, and the IEP had ended by then.</summary>
    [Fact]
    public async Task OneThatWasPlannedForAfterTheEndOfTheIep_BelongsToItsLastDay()
    {
        using Recording r = await RecordingAsync();
        await YearAsync(r.World, "2029-09-01", "2030-06-30", ("T2", "2030-01-05", "2030-01-19"), ("T3", "2030-01-20", "2030-06-20"));
        await ShowAsync(r);
        await PlanAsync(r.Huda, r.Iep, r.Service, (1, "2030-01-21"));
        await ReadAsync(TryNotHeldAsync(r.Mohamed, r.Sessions[0]));
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        MoveToDate("2030-01-22", 10);
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        JsonElement[] terms = [.. (await GetAsync(guardian, $"/api/v1/iep/my-children/{r.World.Student}/ieps")).GetProperty("terms").EnumerateArray()];

        JsonElement shown = Assert.Single(ItemsIn(await PageAsync(guardian, r, $"?termId={Id(terms.Single(t => Text(t, "nameEn") == "T2"))}")));

        Assert.Equal(("NotHeld", "2030-01-21"), (Text(shown, "status"), Text(shown, "plannedDate")));
        Assert.Empty(ItemsIn(await PageAsync(guardian, r)));
    }

    [Fact]
    public async Task TheyAreTold_WhenASessionThatTheyCanRead_IsShownAgain_AndWhenThePartIsShownWithOneInIt()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await DrainOutboxAsync();
        await ReadAllAsync(guardian);

        // With no session to read there is no news in it, and signing one is none.
        await ShowAsync(r);
        await CompleteAsync(r, 0);
        Assert.Empty(await NewsAsync(guardian));

        // Being hidden is none either, nor is showing one that is only Planned, nor one while the part is off.
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], true));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[1], true));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[1], false));
        await ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view", new { guardianSees = GoalsAndServices }));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], false));
        Assert.Empty(await NewsAsync(guardian));

        await ShowAsync(r);
        JsonElement told = Assert.Single(await NewsAsync(guardian));
        Assert.Equal($"/my-children/{r.World.Student}/iep", Text(told, "link"));
        await ReadAllAsync(guardian);

        // Shown, and hidden again before the message goes out.
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], true));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], false));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], true));
        Assert.Single(await NewsAsync(guardian));
        await ReadAsync(TryHideSessionAsync(r.Huda, r.Sessions[0], false));
        Assert.Equal(2, (await NewsAsync(guardian)).Length);

        async Task<JsonElement[]> NewsAsync(HttpClient client)
        {
            await DrainOutboxAsync();
            return await ToldAsync(client, NewsKey);
        }
    }

    [Fact]
    public async Task AskingForThem_TakesTheSameQueries_HoweverManyThereAre()
    {
        using Recording r = await RecordingAsync();
        using HttpClient guardian = await GuardianAsync(SalemsPhone);
        await ShowAsync(r);
        await CompleteAsync(r, 0);
        await PageAsync(guardian, r);
        using QueryCounter queries = new();
        await PageAsync(guardian, r);
        int forOne = queries.Count;
        await CompleteAsync(r, 1);
        await CompleteAsync(r, 2);

        // Once before it counts: the check of the sign-in is cached for a few seconds only.
        await PageAsync(guardian, r);
        queries.Reset();
        Assert.Equal(3, ItemsIn(await PageAsync(guardian, r)).Length);
        Assert.Equal(forOne, queries.Count);
    }

    private static string UrlOf(Recording r) => $"/api/v1/iep/my-children/{r.World.Student}/ieps/{Id(r.Iep)}/sessions";

    private static Task<JsonElement> PageAsync(HttpClient guardian, Recording r, string query = "") => GetAsync(guardian, $"{UrlOf(r)}{query}");

    private static JsonElement[] ItemsIn(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    /// <summary>Turns the part on, beside the ones that were confirmed with the activation.</summary>
    private static Task<JsonElement> ShowAsync(Recording r) =>
        ReadAsync(TryPutAsync(r.Huda, r.Iep, "guardian-view", new { guardianSees = new[] { "GoalsAndObjectives", "Services", Part } }));

    private static Task ReadAllAsync(HttpClient guardian) =>
        SendAsync(guardian, HttpMethod.Post, "/api/v1/notifications/me/read-all", null, HttpStatusCode.NoContent);
}
