using System.Net;
using System.Text.Json;
using Xunit.Abstractions;

namespace Integration.Tests.SpecialEducation;

/// <summary>What one more item costs when a checklist is saved by hand or loaded from a file: a few writes, and no reading
/// of the whole catalog again.</summary>
public sealed class ChecklistQueryCountTests(ApiFactory factory, ITestOutputHelper output) : ChecklistLoadTestBase(factory)
{
    private const int Few = 5;
    private const int Many = 25;

    /// <summary>An item is a skill item, its objective and their links, each looked up and written.</summary>
    private const int MostPerItem = 8;

    [Fact]
    public async Task SavingByHand_CostsAFewQueriesForEachItem()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        List<(string What, int Few, int Many)> measured = [];

        (int Create, int Same, int Edit) few = await HandAsync(layla, place, "FEW", Few);
        (int Create, int Same, int Edit) many = await HandAsync(layla, place, "MANY", Many);
        measured.Add(("create by hand", few.Create, many.Create));
        measured.Add(("save unchanged", few.Same, many.Same));
        measured.Add(("save with every item edited", few.Edit, many.Edit));
        AssertFewPerItem(measured);
    }

    [Fact]
    public async Task LoadingAFile_CostsAFewQueriesForEachRow_WithKnownAndNewRowsMixed()
    {
        using HttpClient layla = await LaylaAsync();
        Place place = await PlaceAsync(layla);
        List<(string What, int Few, int Many)> measured = [];

        (int Load, int Mixed) few = await FileAsync(layla, place, "LFEW", Few);
        (int Load, int Mixed) many = await FileAsync(layla, place, "LMANY", Many);
        measured.Add(("load", few.Load, many.Load));
        measured.Add(("load again, known and new rows mixed", few.Mixed, many.Mixed));
        AssertFewPerItem(measured);
    }

    private static async Task<(int Create, int Same, int Edit)> HandAsync(HttpClient layla, Place place, string code, int count)
    {
        using QueryCounter queries = new("CatalogDbContext");
        CheckItem[] items = [.. Enumerable.Range(0, count).Select(i => Item(place, $"{code} {i}") with { Goal = Text($"Goal {code} {i % 3}") })];
        JsonElement created = await SendAsync(layla, HttpMethod.Post, Checklists, Body(place, code, items), HttpStatusCode.Created);
        int create = queries.Count;

        items = [.. items.Zip(ItemsOf(created), (sent, read) => sent with { Id = Id(read) })];
        queries.Reset();
        await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{Id(created)}", Body(place, code, items), HttpStatusCode.OK);
        int same = queries.Count;

        items = [.. items.Select((item, i) => item with { Name = Text($"{code} edited {i}"), HomeActivity = Text("Read together") })];
        queries.Reset();
        await SendAsync(layla, HttpMethod.Put, $"{Checklists}/{Id(created)}", Body(place, code, items), HttpStatusCode.OK);
        return (create, same, queries.Count);
    }

    private static async Task<(int Load, int Mixed)> FileAsync(HttpClient layla, Place place, string code, int count)
    {
        using QueryCounter queries = new("CatalogDbContext");
        object fields = Body(place, code, null);
        JsonElement created = await ConfirmAsync(layla, fields, FileOf([.. Enumerable.Range(0, count).Select(i => Row($"{code} {i}"))]));
        int load = queries.Count;

        // Every second row is known and changed, and every other one is new.
        byte[] mixed = FileOf([.. Enumerable.Range(0, count).Select(i => i % 2 == 0
            ? Row($"{code} {i}") with { Ages = "24-35", HomeAr = "اقرأ معه", HomeEn = "Read together" }
            : Row($"{code} new {i}"))]);
        queries.Reset();
        await UploadAsync(layla, $"{Checklists}/{Id(created)}/load", fields, mixed, HttpStatusCode.OK);
        return (load, queries.Count);

        // The goals are its own, so that neither checklist finds the ones of the other.
        FileRow Row(string item) => new(item) { GoalAr = $"هدف {code}", GoalEn = $"Goal {code}" };
    }

    private static object Body(Place place, string code, CheckItem[]? items) => new
    {
        code, nameAr = $"قائمة {code}", nameEn = $"Checklist {code}",
        attributes = new { discipline = place.Discipline, masteryRule = EightyInThree }, items,
    };

    private void AssertFewPerItem(List<(string What, int Few, int Many)> measured)
    {
        string text = string.Join("; ", measured.Select(m => $"{m.What}: {m.Few} for {Few}, {m.Many} for {Many}, {(m.Many - m.Few) / (double)(Many - Few):0.0} each"));
        output.WriteLine(text);
        Assert.True(measured.TrueForAll(m => m.Many - m.Few <= MostPerItem * (Many - Few)), text);
    }
}
