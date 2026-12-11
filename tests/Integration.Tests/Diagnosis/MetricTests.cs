using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Diagnosis plan A3 and revision 2: metrics per diagnosis and core metrics are Catalog skills rated 0–10 or
/// quantities with a unit and a target; the discipline is an editable discipline, by default the domain's.</summary>
public sealed class MetricTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, params object[] metrics) =>
        client.PutAsJsonAsync(TestApi.Url($"{Dx}/{path}"), new { metrics });

    [Fact]
    public async Task Metrics_AreSkillsOfTheBank_SharedAcrossDiagnoses_AndChecked()
    {
        using HttpClient ahmed = await AhmedAsync();
        MetricWorld world = await MetricWorld.CreateAsync(ahmed);
        Guid asd = Id(await DiagnosisAsync(ahmed, "ASD"));
        Guid adhd = Id(await DiagnosisAsync(ahmed, "ADHD"));

        HttpResponseMessage set = await PutAsync(ahmed, $"diagnoses/{asd}/metrics", world.Metric(0), world.Metric(1, "Psychology", "Both"));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        JsonElement metrics = await set.ReadAsync<JsonElement>();
        Assert.Equal(2, metrics.GetArrayLength());
        Assert.Equal("Expression", metrics[0].GetProperty("headingNameEn").GetString());
        Assert.Equal("SLT", metrics[0].GetProperty("disciplineCode").GetString());
        Assert.Equal(JsonValueKind.Null, metrics[0].GetProperty("unit").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"diagnoses/{adhd}/metrics", world.Metric(1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, "core-metrics", world.Metric(2, "SpecialEducation"))).StatusCode);

        // Twice in one list, a target without a unit, an unknown skill: refused.
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics", world.Metric(0), world.Metric(0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics",
            new { skillId = world.Skills[0], threshold = 5, disciplineId = world.Discipline("Psychology"), respondent = "Staff" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics",
            new { skillId = Guid.NewGuid(), disciplineId = world.Discipline("Psychology"), respondent = "Staff" })).StatusCode);

        // A quantity needs a unit and a target. Without a discipline and without a domain default: refused.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"diagnoses/{adhd}/metrics", world.Metric(1),
            new { skillId = world.Skills[3], unit = "words/min", threshold = 70, higherIsBetter = true, disciplineId = world.Discipline("Psychology"), respondent = "Staff" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(ahmed, $"diagnoses/{adhd}/metrics", new { skillId = world.Skills[3], respondent = "Staff" })).StatusCode);

        // With a default discipline for the domain, the metric takes it.
        HttpResponseMessage defaults = await ahmed.PutAsJsonAsync(TestApi.Url($"{Dx}/domain-disciplines"),
            new { items = new[] { new { domainId = world.DomainId, disciplineId = world.Discipline("OccupationalTherapy") } } });
        Assert.True(defaults.StatusCode == HttpStatusCode.OK, await defaults.Content.ReadAsStringAsync());
        JsonElement withDefault = await (await PutAsync(ahmed, $"diagnoses/{adhd}/metrics", world.Metric(1), new { skillId = world.Skills[3], respondent = "Staff" }))
            .ReadAsync<JsonElement>();
        Assert.Equal("OT", withDefault[1].GetProperty("disciplineCode").GetString());

        JsonElement bank = await (await ahmed.GetAsync(TestApi.Url($"{Dx}/metric-bank?search=Skill 2"))).ReadAsync<JsonElement>();
        JsonElement shared = bank.EnumerateArray().Single(b => b.GetProperty("skillId").GetGuid() == world.Skills[1]);
        Assert.Equal(2, shared.GetProperty("diagnosisIds").GetArrayLength());
        JsonElement options = await (await ahmed.GetAsync(TestApi.Url($"{Dx}/metric-options"))).ReadAsync<JsonElement>();
        Assert.Contains(options.GetProperty("headings").EnumerateArray(), h => h.GetProperty("id").GetGuid() == world.HeadingId);
    }

    [Fact]
    public async Task NewMetric_CreatesOneCatalogSkill_UnderANewHeading()
    {
        using HttpClient ahmed = await AhmedAsync();
        MetricWorld world = await MetricWorld.CreateAsync(ahmed, skills: 1);
        Guid asd = Id(await DiagnosisAsync(ahmed, "ASD"));
        HttpResponseMessage set = await PutAsync(ahmed, $"diagnoses/{asd}/metrics", world.Metric(0), new
        {
            newMetric = new { nameAr = "يحافظ على التواصل البصري", nameEn = "Keeps eye contact", domainId = world.DomainId, newHeadingNameAr = "التفاعل", newHeadingNameEn = "Interaction" },
            disciplineId = world.Discipline("Psychology"), respondent = "Staff",
        });
        Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync());
        JsonElement metrics = await set.ReadAsync<JsonElement>();
        Assert.Equal("Interaction", metrics[1].GetProperty("headingNameEn").GetString());
        JsonElement skills = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?search=eye contact"))).ReadAsync<JsonElement>();
        Assert.Equal(1, skills.GetProperty("totalCount").GetInt32());

        // Sending the list back keeps the new metric and creates nothing more.
        Guid skill = metrics[1].GetProperty("skillId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics", world.Metric(0),
            new { skillId = skill, disciplineId = world.Discipline("Psychology"), respondent = "Staff" })).StatusCode);
        skills = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?search=eye contact"))).ReadAsync<JsonElement>();
        Assert.Equal(1, skills.GetProperty("totalCount").GetInt32());
    }
}
