using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Diagnosis;

/// <summary>A school (Students' <see cref="SchoolWorld"/>), Catalog metrics, two diagnoses with metrics (one metric
/// shared), a core metric, and student A in group 1A (taught Math by Noura) and student B in group 1B. Made-up data.</summary>
internal sealed record DxWorld(SchoolWorld School, MetricWorld Metrics, JsonElement Asd, JsonElement Adhd, Guid StudentA, Guid StudentB)
{
    public static async Task<DxWorld> CreateAsync(HttpClient ahmed, HttpClient sara, Guid riyadh, Guid jeddah)
    {
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, riyadh, jeddah);
        MetricWorld metrics = await MetricWorld.CreateAsync(ahmed, skills: 5);
        JsonElement asd = await DiagnosisDefinitionTests.DiagnosisAsync(ahmed, "ASD");
        JsonElement adhd = await DiagnosisDefinitionTests.DiagnosisAsync(ahmed, "ADHD");
        await PutMetricsAsync(ahmed, $"diagnoses/{asd.GetProperty("id").GetGuid()}/metrics",
            metrics.Metric(0, "SpeechLanguage", "Both"), metrics.Metric(1, "Psychology"));
        await PutMetricsAsync(ahmed, $"diagnoses/{adhd.GetProperty("id").GetGuid()}/metrics",
            metrics.Metric(1, "Psychology"), metrics.Metric(2, "SubjectTeacher"));
        await PutMetricsAsync(ahmed, "core-metrics", metrics.Metric(3, "SpecialEducation"));

        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid a = (await StudentFileTests.RegisterWithGuardianAsync(sara, riyadh, saudi, "1700000001")).GetProperty("id").GetGuid();
        Guid b = (await StudentFileTests.RegisterWithGuardianAsync(sara, riyadh, saudi, "1700000002", "فهد")).GetProperty("id").GetGuid();
        await EnrolAsync(sara, a, school, school.GroupA);
        await EnrolAsync(sara, b, school, school.GroupB);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{riyadh}/assignments", new
        {
            userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead",
        }, HttpStatusCode.Created);
        return new DxWorld(school, metrics, asd, adhd, a, b);
    }

    public Guid AsdId => Asd.GetProperty("id").GetGuid();

    public Guid AdhdId => Adhd.GetProperty("id").GetGuid();

    private static async Task EnrolAsync(HttpClient sara, Guid student, SchoolWorld w, Guid group) =>
        await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"/api/v1/students/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = group, programId = w.Program }, HttpStatusCode.Created);

    private static async Task PutMetricsAsync(HttpClient client, string path, params object[] metrics)
    {
        HttpResponseMessage response = await client.PutAsJsonAsync(TestApi.Url($"{DiagnosisDefinitionTests.Dx}/{path}"), new { metrics });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    /// <summary>The scale, level and field ids of a diagnosis made by <see cref="DiagnosisDefinitionTests.DiagnosisAsync"/>.</summary>
    public static (Guid Scale, Guid Mild, Guid Iq, Guid Db) Ids(JsonElement d) =>
        (d.GetProperty("scales")[0].GetProperty("id").GetGuid(), d.GetProperty("scales")[0].GetProperty("levels")[0].GetProperty("id").GetGuid(),
            d.GetProperty("fields")[0].GetProperty("id").GetGuid(), d.GetProperty("fields")[1].GetProperty("id").GetGuid());
}
