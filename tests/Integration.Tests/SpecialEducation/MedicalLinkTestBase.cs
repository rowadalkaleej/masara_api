using System.Net;
using System.Text.Json;

namespace Integration.Tests.SpecialEducation;

/// <summary>A category or diagnosis and the entries it is linked to: what the link, offer and gap tests share.</summary>
public abstract class MedicalLinkTestBase(ApiFactory factory) : ObjectiveTestBase(factory)
{
    protected const string Categories = $"{Catalog}/medical-categories";
    protected const string Diagnoses = $"{Catalog}/medical-diagnoses";
    protected const string Disciplines = $"{Catalog}/disciplines";
    protected const string Specializations = $"{Catalog}/specializations";
    protected const string SessionForms = $"{Catalog}/session-forms";

    /// <summary>The kinds an offer is asked for, by their route.</summary>
    protected static readonly string[] OfferedKinds = ["disciplines", "skill-items", "tools", "services", "accommodations", "session-forms"];

    /// <summary>The kinds a category or diagnosis is linked to: the offered ones and the specializations it requires.</summary>
    protected static readonly string[] LinkedKinds = ["specializations", .. OfferedKinds];

    protected static Task<Guid> CategoryAsync(HttpClient layla, string code) => CreateAsync(layla, Categories, Named(code));

    protected static Task<Guid> DiagnosisAsync(HttpClient layla, string code, Guid category) =>
        CreateAsync(layla, Diagnoses, Named(code, parentId: category));

    /// <summary>A new active entry of any linked kind, a session form published. The place holds the discipline and the skill area it
    /// may need.</summary>
    protected static async Task<Guid> EntryAsync(HttpClient layla, Place place, string kind, string code)
    {
        Guid entry = await CreateAsync(layla, $"{Catalog}/{kind}", kind switch
        {
            "skill-items" => Named(code, parentId: place.SkillArea, attributes: new { type = "Rating", discipline = place.Discipline }),
            "tools" or "session-forms" => Named(code, attributes: new { discipline = place.Discipline }),
            "services" => Named(code, attributes: new { mode = "Both", sessionMinutes = 45, sessionsPerWeek = 2 }),
            "accommodations" => Named(code, attributes: new { type = "Tests" }),
            _ => Named(code),
        });
        if (kind == "session-forms")
        {
            await layla.PublishSessionFormAsync(entry);
        }

        return entry;
    }

    protected static Task<JsonElement> LinkAsync(HttpClient client, string medical, Guid entry, HttpStatusCode expected = HttpStatusCode.OK) =>
        SendAsync(client, HttpMethod.Put, $"{medical}/links/{entry}", null, expected);

    protected static Task<JsonElement> UnlinkAsync(HttpClient client, string medical, Guid entry, HttpStatusCode expected = HttpStatusCode.OK) =>
        SendAsync(client, HttpMethod.Delete, $"{medical}/links/{entry}", null, expected);

    protected static async Task SetStateAsync(HttpClient layla, string url, bool active) =>
        await SendAsync(layla, HttpMethod.Post, $"{url}/{(active ? "activate" : "deactivate")}", null, HttpStatusCode.OK);

    /// <summary>The tab of one kind as the reader sees it: the code of each entry, with a star when it is inherited.</summary>
    protected static async Task<string[]> TabAsync(HttpClient client, string medical, string kind) => Tab(await GetAsync(client, $"{medical}/links"), kind);

    protected static string[] Tab(JsonElement page, string kind) =>
        [.. page.GetProperty("kinds").EnumerateArray().Single(k => k.GetProperty("segment").GetString() == kind).GetProperty("entries").EnumerateArray()
            .Select(e => e.GetProperty("code").GetString() + (e.GetProperty("isInherited").GetBoolean() ? "*" : string.Empty))];

    protected static string[] Texts(JsonElement list) => [.. list.EnumerateArray().Select(t => t.GetString()!)];

    /// <summary>The shared default form there is from the first start.</summary>
    protected static async Task<string> SharedDefaultAsync(HttpClient client) =>
        $"{SessionForms}/{Id(Assert.Single(await ItemsAsync(client, $"{SessionForms}?search=DEFAULT")))}";
}
