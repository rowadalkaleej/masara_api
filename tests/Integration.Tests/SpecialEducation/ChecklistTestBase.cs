using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Outbox;
using Catalog.Contracts.Checklists;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.SpecialEducation;

/// <summary>Building a checklist the way the hand form does: the whole checklist is saved, with its items in order.</summary>
public abstract class ChecklistTestBase(ApiFactory factory) : ObjectiveTestBase(factory)
{
    protected const string Checklists = $"{Catalog}/checklists";

    protected static readonly object EightyInThree = new { percent = 80, sessions = 3, consecutive = true };

    /// <summary>One item of the form.</summary>
    protected sealed record CheckItem
    {
        public Guid? Id { get; init; }
        public object? Section { get; init; }
        public object? Name { get; init; }
        public string? Type { get; init; }
        public object? Unit { get; init; }
        public decimal? Target { get; init; }
        public string? Direction { get; init; }
        public int? AgeFromMonths { get; init; }
        public int? AgeToMonths { get; init; }
        public Guid? SkillArea { get; init; }
        public object? Goal { get; init; }
        public Guid? Subject { get; init; }
        public Guid? Strategy { get; init; }
        public object? HomeActivity { get; init; }
    }

    /// <summary>A yes or no item with no ages and no goal.</summary>
    protected static CheckItem Item(Place place, string name) =>
        new() { Section = Text("Section A"), Name = Text(name), Type = "YesNo", SkillArea = place.SkillArea };

    protected static object Text(string en) => new { ar = $"نص {en}", en };

    protected static object Checklist(Place place, params CheckItem[] items) => Checklist(place, "Speech checklist", items);

    /// <summary>Without <paramref name="items"/> they are left out of the body.</summary>
    protected static object Checklist(Place place, string name, CheckItem[]? items = null, object? masteryRule = null) => new
    {
        code = "CHECK", nameAr = $"قائمة {name}", nameEn = name,
        attributes = new { discipline = place.Discipline, masteryRule = masteryRule ?? EightyInThree }, items,
    };

    /// <summary>Saves the checklist with these items, and returns them as they are read afterwards.</summary>
    protected static async Task<JsonElement[]> SaveAsync(HttpClient client, Guid checklist, Place place, params CheckItem[] items)
    {
        await SendAsync(client, HttpMethod.Put, $"{Checklists}/{checklist}", Edit(place, items), HttpStatusCode.OK);
        return ItemsOf(await GetAsync(client, $"{Checklists}/{checklist}"));
    }

    protected static async Task AssertRefusedAsync(HttpClient client, Guid checklist, Place place, string field, params CheckItem[] items)
    {
        HttpResponseMessage response = await client.PutAsJsonAsync(TestApi.Url($"{Checklists}/{checklist}"), Edit(place, items));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
        Assert.Contains($"\"{field}\"", text, StringComparison.Ordinal);
    }

    protected static Task<HttpResponseMessage> PostRawAsync(HttpClient client, string url, object body) => client.PostAsJsonAsync(TestApi.Url(url), body);

    protected static JsonElement[] ItemsOf(JsonElement checklist) =>
        [.. checklist.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("items").EnumerateArray())];

    protected static string[] Names(JsonElement checklist) => [.. ItemsOf(checklist).Select(Name)];

    protected static string Name(JsonElement item) => item.GetProperty("name").GetProperty("en").GetString()!;

    protected static async Task<JsonElement> OnlyObjectiveAsync(HttpClient client, JsonElement item) =>
        Assert.Single((await GetAsync(client, $"{SkillItems}/{Id(item)}/objectives")).EnumerateArray());

    /// <summary>No module starts a diagnosis with a checklist yet, so the tests tell the catalog themselves, the way that
    /// module will: on the outbox.</summary>
    protected async Task StartDiagnosisAsync(Guid checklist, int version)
    {
        using (IServiceScope scope = Factory.Services.CreateScope())
        {
            SharedDbContext db = scope.ServiceProvider.GetRequiredService<SharedDbContext>();
            db.Outbox().Enqueue(new DiagnosisStartedWithChecklist(Guid.CreateVersion7(), DateTimeOffset.UtcNow, checklist, version));
            await db.SaveChangesAsync();
        }

        await Factory.ProcessOutboxAsync();
    }

    /// <summary>The list of versions, as "2 current used".</summary>
    protected static async Task<string[]> VersionsAsync(HttpClient client, Guid checklist) =>
    [
        .. (await GetAsync(client, $"{Checklists}/{checklist}/versions")).EnumerateArray().Select(v =>
            $"{v.GetProperty("number").GetInt32()}{(v.GetProperty("isCurrent").GetBoolean() ? " current" : "")}{(v.GetProperty("isUsed").GetBoolean() ? " used" : "")}"),
    ];

    protected static Task<JsonElement> VersionAsync(HttpClient client, Guid checklist, int number) =>
        GetAsync(client, $"{Checklists}/{checklist}/versions/{number}");

    protected static void AssertSame(JsonElement before, JsonElement after)
    {
        foreach (string part in new[] { "nameAr", "nameEn", "discipline", "masteryRule", "sections" })
        {
            Assert.True(JsonElement.DeepEquals(before.GetProperty(part), after.GetProperty(part)), $"{part}: {before.GetProperty(part)} is now {after.GetProperty(part)}");
        }
    }

    /// <summary>The code is fixed, so an edit leaves it out.</summary>
    private static object Edit(Place place, CheckItem[] items) => new
    {
        nameAr = "قائمة Speech checklist", nameEn = "Speech checklist",
        attributes = new { discipline = place.Discipline, masteryRule = EightyInThree }, items,
    };
}
