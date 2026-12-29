using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.SpecialEducation;

/// <summary>
/// The people and the entries the goal and objective tests share. Layla is the Head Supervisor (the catalog maintainer),
/// Huda is a Supervisor in Riyadh, Mohamed is a specialist (a care team member).
/// </summary>
public abstract class ObjectiveTestBase(ApiFactory factory) : AcceptanceBase(factory)
{
    protected const string Catalog = "/api/v1/catalog";
    protected const string Domains = $"{Catalog}/domains";
    protected const string SkillAreas = $"{Catalog}/skill-areas";
    protected const string SkillItems = $"{Catalog}/skill-items";
    protected const string Goals = $"{Catalog}/goals";
    protected const string Objectives = $"{Catalog}/objectives";
    protected const string Strategies = $"{Catalog}/teaching-strategies";

    /// <summary>A domain with a goal, a skill area and a discipline: what an objective and its skill items sit under.</summary>
    protected sealed record Place(Guid Domain, Guid Goal, Guid SkillArea, Guid Discipline);

    protected static async Task<Place> PlaceAsync(HttpClient layla, string domainCode = "COG")
    {
        Guid domain = await CreateAsync(layla, Domains, Named(domainCode));
        return new(
            domain,
            await CreateAsync(layla, Goals, Named("GOAL", parentId: domain)),
            await CreateAsync(layla, SkillAreas, Named("AREA", parentId: domain)),
            await CreateAsync(layla, $"{Catalog}/disciplines", Named("DISC")));
    }

    protected static Task<Guid> RatedItemAsync(HttpClient layla, Place place, string code) =>
        CreateAsync(layla, SkillItems, Named(code, parentId: place.SkillArea, attributes: new { type = "Rating", discipline = place.Discipline }));

    protected static Task<Guid> QuantityItemAsync(HttpClient layla, Place place, string code, decimal target) =>
        CreateAsync(layla, SkillItems, Named(code, parentId: place.SkillArea, attributes: new
        {
            type = "Quantity", discipline = place.Discipline, unit = new { ar = "كلمة في الدقيقة", en = "words per minute" }, target, direction = "HigherIsBetter",
        }));

    protected static object Named(string code, string name = "Entry", Guid? parentId = null, object? attributes = null, object? links = null) =>
        new { code, nameAr = $"مدخل {code}", nameEn = $"{name} {code}", parentId, attributes, links };

    protected static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    protected static string[] Codes(IEnumerable<JsonElement> entries) =>
        [.. entries.Select(i => i.GetProperty("code").GetString()!).Order(StringComparer.Ordinal)];

    protected static string[] AttributeNames(JsonElement entry) =>
        [.. entry.GetProperty("attributes").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    protected static Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected) =>
        SchoolWorld.SendAsync(client, method, url, body, expected);

    protected static Task<JsonElement> GetAsync(HttpClient client, string url) => SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    protected static async Task<Guid> CreateAsync(HttpClient client, string url, object body) =>
        Id(await SendAsync(client, HttpMethod.Post, url, body, HttpStatusCode.Created));

    /// <summary>Publishes the Draft of a session form. Until then nobody is offered the form.</summary>
    protected static Task<JsonElement> PublishAsync(HttpClient layla, Guid form, bool reachesRunningIeps = false) =>
        SendAsync(layla, HttpMethod.Post, $"{Catalog}/session-forms/{form}/publish", new { reachesRunningIeps }, HttpStatusCode.OK);

    protected static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url) =>
        [.. (await GetAsync(client, $"{url}{(url.Contains('?', StringComparison.Ordinal) ? '&' : '?')}pageSize=100")).GetProperty("items").EnumerateArray()];

    /// <summary>The entry is refused, and the answer names the field.</summary>
    protected static async Task AssertInvalidAsync(HttpClient client, string url, object body, string field)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
        Assert.Contains($"\"{field}\"", text, StringComparison.Ordinal);
    }

    /// <summary>The delete is refused, the answer names what uses the entry, and the usage route says the same.</summary>
    protected static async Task AssertInUseAsync(HttpClient client, string url, string kind)
    {
        JsonElement refused = await SendAsync(client, HttpMethod.Delete, url, null, HttpStatusCode.Conflict);
        Assert.EndsWith(".in_use", refused.GetProperty("code").GetString(), StringComparison.Ordinal);
        foreach (JsonElement usage in new[] { refused.GetProperty("usage"), await GetAsync(client, $"{url}/usage") })
        {
            Assert.Contains(usage.EnumerateArray(), u => u.GetProperty("kind").GetString() == kind && u.GetProperty("count").GetInt32() == 1);
        }

        await GetAsync(client, url);
    }

    protected async Task<HttpClient> LaylaAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "layla", "special_education_supervisor");
        return await SignInNewUserAsync("layla");
    }

    protected Task<HttpClient> MohamedAsync() => Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

    /// <summary>Everyone who reads the catalog and does not maintain it: an administrator, the Branch Manager, a Supervisor
    /// and a care team member.</summary>
    protected async Task<HttpClient[]> ReadersAsync()
    {
        HttpClient ahmed = await AhmedAsync();
        await CreateUserAsync(ahmed, "huda", "branch_special_education_supervisor", Riyadh);
        return [ahmed, await SaraAsync(), await SignInNewUserAsync("huda", Riyadh), await MohamedAsync()];
    }

    protected async Task<HttpClient> GuardianAsync()
    {
        using HttpClient ahmed = await AhmedAsync();
        await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1700000071");
        string token = await Factory.Emails.WaitForTokenAsync("g1700000071@parents.test");
        HttpClient client = Factory.CreateClient();
        await SendAsync(client, HttpMethod.Post, "/api/v1/identity/auth/reset-password", new { token, newPassword = NewPassword }, HttpStatusCode.NoContent);
        JsonElement login = await SendAsync(client, HttpMethod.Post, "/api/v1/identity/auth/login/phone",
            new { phone = "0580000071", password = NewPassword }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        return client;
    }

    protected async Task<Guid> SubjectAsync(string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        return await CreateAsync(ahmed, "/api/v1/education/subjects", Named(code));
    }
}
