using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>Catalog skills and a weak/medium/good scale for the Diagnosis tests (the starter seed is off in tests).</summary>
internal sealed record MetricWorld(Guid DomainId, Guid HeadingId, Guid ScaleId, IReadOnlyList<Guid> Skills)
{
    private const string Catalog = "/api/v1/catalog";

    public static async Task<MetricWorld> CreateAsync(HttpClient admin, int skills = 4)
    {
        Guid domain = await PostAsync(admin, "domains", new { code = "COM", nameAr = "التواصل", nameEn = "Communication" });
        Guid heading = await PostAsync(admin, "skill-categories", new { code = "EXP", nameAr = "التعبير", nameEn = "Expression", parentId = domain });
        Guid scale = await PostAsync(admin, "evaluation-scales", new
        {
            code = "WMG-T", nameAr = "ضعيف متوسط جيد", nameEn = "Weak medium good",
            attributes = new
            {
                dimension = "Achievement",
                levels = new[]
                {
                    new { value = 1, code = "WEAK", nameAr = "ضعيف", nameEn = "Weak", meetsMastery = false },
                    new { value = 2, code = "MEDIUM", nameAr = "متوسط", nameEn = "Medium", meetsMastery = false },
                    new { value = 3, code = "GOOD", nameAr = "جيد", nameEn = "Good", meetsMastery = true },
                },
            },
        });
        List<Guid> ids = [];
        for (int i = 1; i <= skills; i++)
        {
            ids.Add(await PostAsync(admin, "skills", new
            {
                code = $"SK-{i}", nameAr = $"مهارة {i}", nameEn = $"Skill {i}", parentId = heading,
                attributes = new { observableBehavior = new { ar = $"سلوك {i}", en = $"Behaviour {i}" } },
            }));
        }

        return new MetricWorld(domain, heading, scale, ids);
    }

    /// <summary>A metric of the bank on the world's scale.</summary>
    public object Metric(int skill, string discipline = "SpeechLanguage", string respondent = "Staff") =>
        new { skillId = Skills[skill], scaleId = ScaleId, discipline, respondent, required = true };

    private static async Task<Guid> PostAsync(HttpClient client, string segment, object body)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url($"{Catalog}/{segment}"), body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{segment}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
