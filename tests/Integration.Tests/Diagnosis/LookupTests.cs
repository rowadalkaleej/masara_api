using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Revision 2 (C1, C3): disciplines and evaluation types are editable tables with seeded defaults; the
/// evaluation rating is 0–10 with an editable meaning per number and a weak-point line. Made-up data.</summary>
public sealed class LookupTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using HttpRequestMessage request = new(method, TestApi.Url($"{Dx}/{path}")) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Disciplines_AreEditable_AndADisciplineInUseIsOnlyDeactivated()
    {
        using HttpClient ahmed = await AhmedAsync();
        MetricWorld world = await MetricWorld.CreateAsync(ahmed, skills: 1);
        Assert.Equal(7, world.Disciplines.Count);

        JsonElement music = await PostAsync(ahmed, "disciplines", new { code = "MUS", nameAr = "العلاج بالموسيقى", nameEn = "Music therapy" });
        await PostAsync(ahmed, "disciplines", new { code = "MUS", nameAr = "س", nameEn = "X" }, HttpStatusCode.Conflict);
        HttpResponseMessage renamed = await SendAsync(ahmed, HttpMethod.Put, $"disciplines/{Id(music)}", new { code = "MUS", nameAr = "الموسيقى", nameEn = "Music", needsSubject = false });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        // Used by a core metric: cannot be deleted, can be deactivated; an inactive discipline takes no new metric.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(ahmed, HttpMethod.Put, "core-metrics",
            new { metrics = new[] { new { skillId = world.Skills[0], disciplineId = Id(music), respondent = "Staff" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(ahmed, HttpMethod.Delete, $"disciplines/{Id(music)}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(ahmed, HttpMethod.Post, $"disciplines/{Id(music)}/status", new { active = false })).StatusCode);
        JsonElement unused = await PostAsync(ahmed, "disciplines", new { code = "TMP", nameAr = "مؤقت", nameEn = "Temporary" });
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(ahmed, HttpMethod.Delete, $"disciplines/{Id(unused)}")).StatusCode);

        // The branch manager reads them but does not define them.
        using HttpClient sara = await SaraAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(sara, HttpMethod.Post, "disciplines", new { code = "X", nameAr = "س", nameEn = "X" })).StatusCode);
    }

    [Fact]
    public async Task EvaluationTypes_KeepOneActiveInitialAndReview_AndThePurposeNeverChanges()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement types = await (await SendAsync(ahmed, HttpMethod.Get, "evaluation-types")).ReadAsync<JsonElement>();
        JsonElement initial = types.EnumerateArray().Single(t => t.GetProperty("code").GetString() == "INITIAL");

        await PostAsync(ahmed, "evaluation-types", new { code = "FIRST", nameAr = "أول", nameEn = "First", purpose = "Initial" }, HttpStatusCode.Conflict);
        await PostAsync(ahmed, "evaluation-types", new { code = "MID", nameAr = "منتصف العام", nameEn = "Mid-year", purpose = "Other" });
        await PostAsync(ahmed, "evaluation-types", new { code = "BAD", nameAr = "س", nameEn = "X", purpose = "Whatever" }, HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(ahmed, HttpMethod.Put, $"evaluation-types/{Id(initial)}",
            new { code = "INITIAL", nameAr = "مبدئي", nameEn = "Initial", purpose = "Review" })).StatusCode);

        // Once the old Initial type is inactive, another may take the purpose.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(ahmed, HttpMethod.Post, $"evaluation-types/{Id(initial)}/status", new { active = false })).StatusCode);
        await PostAsync(ahmed, "evaluation-types", new { code = "FIRST", nameAr = "أول", nameEn = "First", purpose = "Initial" });
    }

    [Fact]
    public async Task Rating_IsZeroToTen_WithMeaningsAndAWeakLine()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement rating = await (await SendAsync(ahmed, HttpMethod.Get, "rating")).ReadAsync<JsonElement>();
        // The default line is school-wide: the Special Education Supervisor (a platform role) may change it.
        Assert.True(rating.GetProperty("canSetDefault").GetBoolean());
        Assert.Equal(Enumerable.Range(0, 11), rating.GetProperty("levels").EnumerateArray().Select(l => l.GetProperty("value").GetInt32()));
        Assert.Equal(7, rating.GetProperty("weakBelow").GetInt32());

        object[] levels = [.. Enumerable.Range(0, 11).Select(v => new { value = v, meaningAr = $"معنى {v}", meaningEn = $"Meaning {v}" })];
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(ahmed, HttpMethod.Put, "rating/levels", new { levels })).StatusCode);
        object[] missing = [.. levels.Take(10)];
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(ahmed, HttpMethod.Put, "rating/levels", new { levels = missing })).StatusCode);
        object[] outside = [.. levels, new { value = 11, meaningAr = "س", meaningEn = "X" }];
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(ahmed, HttpMethod.Put, "rating/levels", new { levels = outside })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(ahmed, HttpMethod.Put, "rating/weak-below", new { weakBelow = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(ahmed, HttpMethod.Put, "rating/weak-below", new { weakBelow = 11 })).StatusCode);
        JsonElement moved = await (await SendAsync(ahmed, HttpMethod.Put, "rating/weak-below", new { weakBelow = 6 })).ReadAsync<JsonElement>();
        Assert.Equal(6, moved.GetProperty("weakBelow").GetInt32());
        Assert.Equal("Meaning 4", moved.GetProperty("levels")[4].GetProperty("meaningEn").GetString());
    }
}
