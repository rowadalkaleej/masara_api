using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Integration.Tests.SpecialEducation;

/// <summary>Age ranges, IEP templates and the entries linked to them: what their tests share.</summary>
public abstract class AgeRangeTestBase(ApiFactory factory) : MedicalLinkTestBase(factory)
{
    protected const string Ranges = $"{Catalog}/age-ranges";
    protected const string Services = $"{Catalog}/services";

    protected const string Templates = $"{Catalog}/iep-templates";

    /// <summary>The settings a template must have, and the three rule numbers.</summary>
    protected static JsonObject TemplateSettings() => new()
    {
        ["length"] = "EndOfAcademicYear", ["noticeDays"] = 14, ["graceDays"] = 7,
        ["behaviourPlan"] = "Hidden", ["transitionPlan"] = "Hidden", ["familyRole"] = "Hidden", ["consultation"] = "Hidden",
        ["sessionsWithoutImprovement"] = 4, ["daysWithoutSession"] = 21, ["followUpCheckDays"] = 28,
        ["masteryRule"] = new JsonObject { ["sessions"] = 3, ["consecutive"] = true },
        ["guardianSees"] = new JsonArray("Progress"),
    };

    protected static object Template(string code, Action<JsonObject>? change = null, string name = "Template")
    {
        JsonObject settings = TemplateSettings();
        change?.Invoke(settings);
        return Named(code, name, attributes: settings);
    }

    protected static Task<Guid> TemplateAsync(HttpClient layla, string code) => CreateAsync(layla, Templates, Template(code));

    protected static async Task<string> StandardUrlAsync(HttpClient client) =>
        $"{Templates}/{Id((await ItemsAsync(client, Templates)).Single(t => t.GetProperty("code").GetString() == "STANDARD"))}";

    protected static object Range(string code, int? startMonths, int? endMonths, string name = "Range") =>
        Named(code, name, attributes: new { startMonths, endMonths });

    protected static Task<Guid> RangeAsync(HttpClient layla, string code, int startMonths, int endMonths) =>
        CreateAsync(layla, Ranges, Range(code, startMonths, endMonths));

    protected static Task<JsonElement> EditRangeAsync(
        HttpClient client, Guid range, string code, int startMonths, int endMonths, HttpStatusCode expected = HttpStatusCode.OK, string name = "Range") =>
        SendAsync(client, HttpMethod.Put, $"{Ranges}/{range}", Range(code, startMonths, endMonths, name), expected);

    /// <summary>The kinds that can be linked to Age ranges, by their route. A new kind is added here to get the shared tests,
    /// and to <see cref="LinkableAsync"/> when an entry of it needs more than a code and names.</summary>
    protected static readonly string[] LinkableKinds = ["goals", "objectives", "services", "accommodations", "session-forms", "checklists", "iep-templates"];

    /// <summary>A new active entry of one of the <see cref="LinkableKinds"/>, linked to the Age ranges.</summary>
    protected static async Task<Guid> LinkableAsync(HttpClient layla, Place place, string kind, string code, params Guid[] ageRanges)
    {
        Guid entry = kind switch
        {
            "goals" => await CreateAsync(layla, Goals, Named(code, parentId: place.Domain)),
            "objectives" => await CreateAsync(layla, Objectives, Named(code, parentId: place.Goal,
                attributes: new { condition = new { ar = "في الفصل", en = "In class" }, criterion = new { ar = "8 من 10", en = "8 of 10" } },
                links: new { skillItems = new[] { await RatedItemAsync(layla, place, $"ITEM-{code}") } })),
            "iep-templates" => await TemplateAsync(layla, code),
            "checklists" => await CreateAsync(layla, $"{Catalog}/checklists", Named(code,
                attributes: new { discipline = place.Discipline, masteryRule = new { percent = 80, sessions = 3, consecutive = true } })),
            _ => await EntryAsync(layla, place, kind, code),
        };
        if (ageRanges.Length > 0)
        {
            await LinkToRangesAsync(layla, $"{Catalog}/{kind}/{entry}", HttpStatusCode.OK, ageRanges);
        }

        return entry;
    }

    /// <summary>Saves the entry as its edit form does: as it is, but for the Age ranges it is linked to.</summary>
    protected static async Task<JsonElement> LinkToRangesAsync(HttpClient client, string url, HttpStatusCode expected, params Guid[] ageRanges)
    {
        JsonElement entry = await GetAsync(client, url);
        return await SendAsync(client, HttpMethod.Put, url, new
        {
            nameAr = entry.GetProperty("nameAr").GetString(),
            nameEn = entry.GetProperty("nameEn").GetString(),
            parentId = entry.GetProperty("parentId").Deserialize<Guid?>(),
            attributes = entry.GetProperty("attributes"),
            links = new { ageRanges },
        }, expected);
    }

    /// <summary>The codes of the Age ranges shown with an entry. None says that it fits every age.</summary>
    protected static string[] RangesOf(JsonElement entry) => [.. entry.GetProperty("ageRanges").EnumerateArray().Select(r => r.GetProperty("code").GetString()!)];

    /// <summary>The same on a saved entry and on a row of its list, by code.</summary>
    protected static string[] LinkedRanges(JsonElement entry) => Codes(entry.GetProperty("links").GetProperty("ageRanges").EnumerateArray());

    /// <summary>What is linked to an Age range: "segment CODE" for each entry, an inactive one in brackets.</summary>
    protected static async Task<string[]> LinkedToRangeAsync(HttpClient client, Guid range) =>
    [
        .. (await GetAsync(client, $"{Ranges}/{range}/links")).GetProperty("kinds").EnumerateArray()
            .SelectMany(k => k.GetProperty("entries").EnumerateArray().Select(e => $"{k.GetProperty("segment").GetString()} {e.GetProperty("code").GetString()}"
                + (e.GetProperty("isActive").GetBoolean() ? string.Empty : " (inactive)"))),
    ];

    /// <summary>The ruler: every Age range from the youngest, an inactive one in brackets.</summary>
    protected static async Task<string[]> RulerAsync(HttpClient client)
    {
        return [.. (await ItemsAsync(client, Ranges)).OrderBy(r => Months(r, "startMonths")).Select(Segment)];

        static string Segment(JsonElement r)
        {
            string text = $"{r.GetProperty("code").GetString()} {Months(r, "startMonths")}-{Months(r, "endMonths")}";
            return r.GetProperty("isActive").GetBoolean() ? text : $"({text})";
        }

        static int Months(JsonElement r, string end) => r.GetProperty("attributes").GetProperty(end).GetInt32();
    }
}
