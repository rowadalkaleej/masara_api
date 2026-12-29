using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Integration.Tests.Diagnosis;

namespace Integration.Tests.Iep;

/// <summary>masara_docs issue 103: who fills a section of a re-diagnosis sees the latest session results of the objective that is linked to a skill item. Looks covers
/// EYE on Salem's IEP, and Answers covers WORDS.</summary>
public sealed class ReDiagnosisSessionResultsTests(ApiFactory factory) : SessionRecordTestBase(factory)
{
    [Fact]
    public async Task AtAnItem_StandTheLastThreeResultsThatCount_OfTheLinkedObjective_AndTheyChangeNothing()
    {
        using Recording r = await RecordingAsync();
        JsonElement[] sessions = await SessionsAsync(r, 8);
        await CoverAsync(r, Looks, "Entry EYE");
        await CoverAsync(r, Answers, "Entry WORDS");
        await HoldEachAsync(
            r.Mohamed, sessions, Score(Own(r.Iep, Looks), 3), Score(Own(r.Iep, Looks), 4), Score(Own(r.Iep, Looks), 6), Score(Own(r.Iep, Looks), 5),
            Percent(Own(r.Iep, Answers), 8, 10), Percent(Own(r.Iep, Answers), 1, 2));

        // Neither a Draft nor an Incomplete session counts, whatever is recorded in it.
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[6]));
        await ReadAsync(TryRecordAsync(r.Mohamed, sessions[6], Record(Score(Own(r.Iep, Looks), 9))));
        await ReadAsync(TryStartAsync(r.Mohamed, sessions[7]));
        JsonElement incomplete = await ReadAsync(TrySignSessionAsync(
            r.Mohamed, sessions[7], RecordOf(Today, null, null, null, Score(Own(r.Iep, Looks), 10)), finishLater: true));
        Assert.Equal("Incomplete", Text(incomplete, "status"));
        SectionCatalog items = r.World.Entries;

        JsonElement started = await StartAgainAsync(r);

        foreach (HttpClient reader in new[] { r.Huda, r.Mohamed })
        {
            JsonElement read = await SpeechOfAsync(reader, r, started);
            Assert.Equal($"{Looks}, Rating: 4 on {Today}, 6 on {Today}, 5 on {Today}", ResultsAt(read, items.Eye));

            // One with too few attempts counts for nothing, and NAME has no objective.
            Assert.Equal($"{Answers}, PercentCorrect: 80 on {Today}", ResultsAt(read, items.Words));
            Assert.Null(ResultsAt(read, items.Name));
        }

        // Nothing is filled in, and the rating of the member alone decides.
        JsonElement section = await SpeechOfAsync(r.Mohamed, r, started);
        Assert.All(ItemsOf(section), i => Assert.All(["rating", "value", "answer", "note"], p => Assert.True(IsNull(i, p), p)));
        section = await ReadAsync(TrySaveAsync(r.Mohamed, Id(section), [Answer(Id(ItemOf(section, items.Eye)), rating: 9)]));
        Assert.Equal((9, false), (Number(ItemOf(section, items.Eye), "rating"), Is(ItemOf(section, items.Eye), "isWeakPoint")));
        Assert.Equal((true, false), (IsNull(ItemOf(section, items.Words), "value"), Is(ItemOf(section, items.Words), "isWeakPoint")));

        // The first diagnosis has none, and the family is told of none.
        JsonElement first = await SpeechOfAsync(r.Huda, r, await GetAsync(r.Huda, DiagnosisUrl(r.World.Diagnosis)));
        Assert.All(ItemsOf(first), i => Assert.True(IsNull(i, "sessionResults")));
        await ReadAsync(SendVersionedAsync(
            r.Huda, HttpMethod.Put, $"{DiagnosisUrl(Id(started))}/parent-items", new { itemIds = new[] { Id(ItemOf(section, items.Eye)) } }, null));
        using HttpClient father = await GuardianAsync(SalemsPhone);
        string child = $"{Diagnosis}/my-children/{r.World.Student}";
        foreach (string url in new[] { $"{child}/diagnosis", $"{child}/educational-diagnoses/{r.World.Diagnosis}", $"{child}/parent-items" })
        {
            string answer = (await GetAsync(father, url)).GetRawText();
            Assert.DoesNotContain("sessionResults", answer, StringComparison.Ordinal);
            Assert.DoesNotContain(Looks, answer, StringComparison.Ordinal);
        }

        // They do read the item itself: what the school answered the first time, and the question to them.
        foreach (string url in new[] { $"{child}/educational-diagnoses/{r.World.Diagnosis}", $"{child}/parent-items" })
        {
            Assert.Contains("Entry EYE", (await GetAsync(father, url)).GetRawText(), StringComparison.Ordinal);
        }

        // Once the diagnosis is closed, nobody rates anything in it.
        await ReadAsync(TryCancelAsync(r.Huda, Id(started)));
        Assert.Null(ResultsAt(await SpeechOfAsync(r.Huda, r, started), items.Eye));
    }

    [Fact]
    public async Task TheyComeFromTheActiveIep_AndElseFromTheLastOneThatRanAndEnded()
    {
        using Recording r = await RecordingAsync();
        await CoverAsync(r, Looks, "Entry EYE");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        await ReadAsync(TryCompleteAsync(r.Huda, r.Iep));
        string ofTheFirst = $"{Looks}, Rating: 6 on {Today}";
        JsonElement started = await StartAgainAsync(r);
        Assert.Equal(ofTheFirst, await AtEyeAsync());

        // Once it is approved, it gives the Draft of a second IEP. That does not run yet, so the first one still counts in the re-diagnosis after it.
        await ApproveAgainAsync(r.Huda, Id(started), r.World.World.Catalog.Developmental);
        await DrainOutboxAsync();
        JsonElement next = (await ListIepsAsync(r.Huda, r.World.Student))[0];
        Assert.Equal("Draft", Text(next, "status"));
        started = await StartAgainAsync(r);
        Assert.Equal(ofTheFirst, await AtEyeAsync());

        // Another IEP runs now, and nothing on it is linked to EYE.
        await SetStatusAsync(Id(next), "Active");
        Assert.Null(await AtEyeAsync());

        // One that was cancelled as a Draft never ran.
        await Factory.ExecuteAsync("update iep.ieps set \"Status\" = 'Draft', \"StartDate\" = null, \"EndDate\" = null where \"Id\" = @id", ("id", Id(next)));
        await ReadAsync(TryCancelIepAsync(r.Huda, next));
        Assert.Equal(ofTheFirst, await AtEyeAsync());

        async Task<string?> AtEyeAsync() => ResultsAt(await SpeechOfAsync(r.Mohamed, r, started), r.World.Entries.Eye);
    }

    /// <summary>They are read as they are now, so the re-diagnosis is started before the days pass.</summary>
    [Fact]
    public async Task ASessionThatIsEnteredLate_StandsWhereItWasHeld_WhateverItsNumber()
    {
        using Recording r = await RecordingAsync();
        await CoverAsync(r, Looks, "Entry EYE");
        JsonElement started = await StartAgainAsync(r);
        MoveToDate("2030-01-23", 10);
        using HttpClient mohamed = await MohamedAsync();
        await HoldOnAsync(0, "2030-01-23", 3);
        await HoldOnAsync(1, "2030-01-23", 4);
        await HoldOnAsync(2, Today, 7);
        Assert.Equal($"{Looks}, Rating: 7 on {Today}, 3 on 2030-01-23, 4 on 2030-01-23", await AtEyeAsync());

        // A fourth one between them takes the first out of the last three.
        await HoldOnAsync(3, Thursday, 5);
        Assert.Equal($"{Looks}, Rating: 5 on {Thursday}, 3 on 2030-01-23, 4 on 2030-01-23", await AtEyeAsync());

        async Task HoldOnAsync(int index, string day, int score)
        {
            await ReadAsync(TryStartAsync(mohamed, r.Sessions[index]));
            await ReadAsync(TrySignSessionAsync(mohamed, r.Sessions[index], RecordOf(day, 45, null, null, Score(Own(r.Iep, Looks), score))));
        }

        async Task<string?> AtEyeAsync() => ResultsAt(await SpeechOfAsync(mohamed, r, started), r.World.Entries.Eye);
    }

    /// <summary>A stopped objective covers its point still, and its results are the latest that there are.</summary>
    [Fact]
    public async Task AnObjectiveThatWasStopped_StillGivesItsResults()
    {
        using Recording r = await RecordingAsync();
        await CoverAsync(r, Looks, "Entry EYE");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        JsonElement started = await StartAgainAsync(r);

        await ReadAsync(TryStopAsync(r.Huda, r.Iep, Own(r.Iep, Looks)));

        Assert.Equal($"{Looks}, Rating: 6 on {Today}", ResultsAt(await SpeechOfAsync(r.Mohamed, r, started), r.World.Entries.Eye));
    }

    [Fact]
    public async Task ReadingTheSection_AsksTheSameOfTheIeps_HoweverManyItemsAreLinked()
    {
        using Recording r = await RecordingAsync();
        await CoverAsync(r, Looks, "Entry EYE");
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6), Percent(Own(r.Iep, Answers), 8, 10), Count(Own(r.Iep, Says), 3));
        JsonElement started = await StartAgainAsync(r);
        using QueryCounter queries = new("IepDbContext");
        Assert.Equal(1, Linked(await SpeechOfAsync(r.Mohamed, r, started)));
        int forOne = queries.Count;
        await CoverAsync(r, Answers, "Entry WORDS");
        await CoverAsync(r, Says, "Entry NAME");
        queries.Reset();

        Assert.Equal(3, Linked(await SpeechOfAsync(r.Mohamed, r, started)));

        Assert.Equal(forOne, queries.Count);

        static int Linked(JsonElement section) => ItemsOf(section).Count(i => !IsNull(i, "sessionResults"));
    }

    private static async Task<JsonElement> CoverAsync(Recording r, string performance, string point)
    {
        JsonElement iep = await OnlyIepAsync(r.Huda, r.World.Student);
        return await ReadAsync(TryEditObjectiveAsync(
            r.Huda, iep, Own(iep, performance), v => v["pointIds"] = new JsonArray([.. PointIds(iep, point).Select(p => (JsonNode)p)])));
    }

    private static Task<JsonElement> StartAgainAsync(Recording r) => ReadAsync(
        SendVersionedAsync(r.Huda, HttpMethod.Post, $"{Diagnosis}/students/{r.World.Student}/re-diagnoses", new { useNewVersionOf = Array.Empty<Guid>() }, null),
        HttpStatusCode.Created);

    private static Task<JsonElement> SpeechOfAsync(HttpClient client, Recording r, JsonElement diagnosis) => GetAsync(
        client, SectionUrl(Id(SectionsOf(diagnosis).Single(s => Id(s.GetProperty("discipline")) == r.World.Entries.Speech))));

    /// <summary>"Looks up, Rating: 4 on 2030-01-15, 6 on 2030-01-15"; null when nothing is there.</summary>
    private static string? ResultsAt(JsonElement section, Guid skillItem)
    {
        JsonElement item = ItemOf(section, skillItem);
        if (IsNull(item, "sessionResults"))
        {
            return null;
        }

        JsonElement linked = item.GetProperty("sessionResults");
        IEnumerable<string> results = linked.GetProperty("results").EnumerateArray()
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"{NumberOf(x, "value"):0.##} on {Text(x, "date")}"));
        return $"{Text(linked, "performanceEn")}, {Text(linked, "measurementType")}: {string.Join(", ", results)}";
    }
}
