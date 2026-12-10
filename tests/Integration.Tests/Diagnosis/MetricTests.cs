using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Diagnosis plan A3: metrics per diagnosis and core metrics are Catalog skills on Catalog scales.</summary>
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
        Assert.Equal("WMG-T", metrics[0].GetProperty("scaleCode").GetString());
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"diagnoses/{adhd}/metrics", world.Metric(1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, "core-metrics", world.Metric(2, "SpecialEducation"))).StatusCode);

        // Twice in one list, a scale and a threshold together, an unknown skill: refused.
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics", world.Metric(0), world.Metric(0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics",
            new { skillId = world.Skills[0], scaleId = world.ScaleId, threshold = 5, discipline = "Psychology", respondent = "Staff" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics",
            new { skillId = Guid.NewGuid(), scaleId = world.ScaleId, discipline = "Psychology", respondent = "Staff" })).StatusCode);

        // A numeric metric needs a threshold and no scale.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"diagnoses/{adhd}/metrics", world.Metric(1),
            new { skillId = world.Skills[3], threshold = 70, higherIsBetter = true, discipline = "Psychology", respondent = "Staff" })).StatusCode);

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
            scaleId = world.ScaleId, discipline = "Psychology", respondent = "Staff",
        });
        Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync());
        JsonElement metrics = await set.ReadAsync<JsonElement>();
        Assert.Equal("Interaction", metrics[1].GetProperty("headingNameEn").GetString());
        JsonElement skills = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?search=eye contact"))).ReadAsync<JsonElement>();
        Assert.Equal(1, skills.GetProperty("totalCount").GetInt32());

        // Sending the list back keeps the new metric and creates nothing more.
        Guid skill = metrics[1].GetProperty("skillId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"diagnoses/{asd}/metrics", world.Metric(0),
            new { skillId = skill, scaleId = world.ScaleId, discipline = "Psychology", respondent = "Staff" })).StatusCode);
        skills = await (await ahmed.GetAsync(TestApi.Url("/api/v1/catalog/skills?search=eye contact"))).ReadAsync<JsonElement>();
        Assert.Equal(1, skills.GetProperty("totalCount").GetInt32());
    }
}
