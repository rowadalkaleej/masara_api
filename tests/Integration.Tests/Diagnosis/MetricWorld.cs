using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Diagnosis;

/// <summary>Catalog skills under one domain and skill area, and the seeded disciplines, for the Diagnosis tests (the
/// starter seed is off in tests; the disciplines, evaluation types and 0–10 rating are always seeded).</summary>
internal sealed record MetricWorld(Guid DomainId, Guid HeadingId, IReadOnlyList<Guid> Skills, IReadOnlyDictionary<string, Guid> Disciplines)
{
    private const string Catalog = "/api/v1/catalog";

    /// <summary>The old discipline names the tests use, by seeded discipline code.</summary>
    private static readonly Dictionary<string, string> Codes = new()
    {
        ["Psychology"] = "PSY", ["SpeechLanguage"] = "SLT", ["OccupationalTherapy"] = "OT", ["PhysicalTherapy"] = "PT",
        ["SpecialEducation"] = "SPED", ["SubjectTeacher"] = "SUBJ", ["Behaviour"] = "BEH",
    };

    public static async Task<MetricWorld> CreateAsync(HttpClient admin, int skills = 4)
    {
        Guid domain = await PostAsync(admin, "domains", new { code = "COM", nameAr = "التواصل", nameEn = "Communication" });
        Guid heading = await PostAsync(admin, "skill-categories", new { code = "EXP", nameAr = "التعبير", nameEn = "Expression", parentId = domain });
        List<Guid> ids = [];
        for (int i = 1; i <= skills; i++)
        {
            ids.Add(await PostAsync(admin, "skills", new
            {
                code = $"SK-{i}", nameAr = $"مهارة {i}", nameEn = $"Skill {i}", parentId = heading,
                attributes = new { observableBehavior = new { ar = $"سلوك {i}", en = $"Behaviour {i}" } },
            }));
        }

        return new MetricWorld(domain, heading, ids, await DisciplinesAsync(admin));
    }

    /// <summary>The seeded disciplines by code.</summary>
    public static async Task<IReadOnlyDictionary<string, Guid>> DisciplinesAsync(HttpClient client)
    {
        JsonElement list = await (await client.GetAsync(TestApi.Url($"{DiagnosisDefinitionTests.Dx}/disciplines"))).ReadAsync<JsonElement>();
        return list.EnumerateArray().ToDictionary(d => d.GetProperty("code").GetString()!, d => d.GetProperty("id").GetGuid());
    }

    /// <summary>The id of a discipline by its old name (Psychology, SpeechLanguage, …) or code.</summary>
    public Guid Discipline(string name) => Disciplines[Codes.GetValueOrDefault(name, name)];

    /// <summary>A metric of the bank, rated 0–10.</summary>
    public object Metric(int skill, string discipline = "SpeechLanguage", string respondent = "Staff") =>
        new { skillId = Skills[skill], disciplineId = Discipline(discipline), respondent, required = true };

    private static async Task<Guid> PostAsync(HttpClient client, string segment, object body)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url($"{Catalog}/{segment}"), body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{segment}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
