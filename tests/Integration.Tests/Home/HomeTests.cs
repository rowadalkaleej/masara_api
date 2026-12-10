using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Diagnosis;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Home;

/// <summary>Role dashboards plan A6: each home part shows only what the caller's roles reach. Made-up data.</summary>
public sealed class HomeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(path));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {text}");
        return JsonElement.Parse(text);
    }

    private static Guid[] BranchIds(JsonElement home) =>
        [.. home.GetProperty("branches").EnumerateArray().Select(b => b.GetProperty("branchId").GetGuid())];

    private static JsonElement Branch(JsonElement home, Guid id) =>
        home.GetProperty("branches").EnumerateArray().Single(b => b.GetProperty("branchId").GetGuid() == id);

    [Fact]
    public async Task Home_IsScopedToEachRole()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        using HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);

        // Organization administrator: every branch, with approval counts.
        JsonElement org = await GetAsync(ahmed, "/api/v1/students/home");
        Assert.Contains(Riyadh, BranchIds(org));
        Assert.Contains(Jeddah, BranchIds(org));
        Assert.Equal(2, Branch(org, Riyadh).GetProperty("active").GetInt32() + Branch(org, Riyadh).GetProperty("applicants").GetInt32());
        Assert.Equal(0, Branch(org, Riyadh).GetProperty("sheetsToApprove").GetInt32());
        Assert.Contains(org.GetProperty("grades").EnumerateArray(),
            g => g.GetProperty("branchId").GetGuid() == Riyadh && g.GetProperty("gradeId").GetGuid() == w.School.G1 && g.GetProperty("students").GetInt32() == 2);

        // Branch manager of Riyadh (teacher in Jeddah): Riyadh only.
        JsonElement manager = await GetAsync(sara, "/api/v1/students/home");
        Assert.Equal([Riyadh], BranchIds(manager));

        // Teacher: no branch counts; her taught student and her Math sheet with no marks yet.
        JsonElement teacher = await GetAsync(noura, "/api/v1/students/home");
        Assert.Empty(teacher.GetProperty("branches").EnumerateArray());
        Assert.Empty(teacher.GetProperty("grades").EnumerateArray());
        Assert.Equal(1, teacher.GetProperty("myStudents").GetInt32());
        JsonElement sheet = Assert.Single(teacher.GetProperty("teaching").EnumerateArray());
        Assert.Equal(w.School.G1Math, sheet.GetProperty("gradeSubjectId").GetGuid());
        Assert.Equal(w.School.GroupA, sheet.GetProperty("groupId").GetGuid());
        Assert.Equal(1, sheet.GetProperty("students").GetInt32());
        Assert.Equal(0, sheet.GetProperty("entered").GetInt32());

        // Education: groups and teachers per branch for the administrator; the teacher sees groups but no teacher count.
        JsonElement education = await GetAsync(ahmed, "/api/v1/education/home");
        Assert.True(Branch(education, Riyadh).GetProperty("groups").GetInt32() >= 2);
        Assert.Equal(1, Branch(education, Riyadh).GetProperty("teachers").GetInt32());
        JsonElement teacherEducation = await GetAsync(noura, "/api/v1/education/home");
        Assert.Equal([Riyadh], BranchIds(teacherEducation));
        Assert.Equal(JsonValueKind.Null, Branch(teacherEducation, Riyadh).GetProperty("teachers").ValueKind);
    }

    [Fact]
    public async Task DiagnosisHome_ShowsTasksToTheRightPeople()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        using HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);

        // A teacher's suspected diagnosis waits for someone who can verify it, not for her.
        await PostAsync(noura, $"students/{w.StudentA}/diagnoses", new { input = new { diagnosisId = w.AsdId } });
        JsonElement admin = await GetAsync(ahmed, "/api/v1/diagnosis/home");
        JsonElement suspected = Assert.Single(admin.GetProperty("suspected").EnumerateArray());
        Assert.Equal(w.StudentA, suspected.GetProperty("student").GetProperty("id").GetGuid());
        JsonElement before = await GetAsync(noura, "/api/v1/diagnosis/home");
        Assert.Empty(before.GetProperty("suspected").EnumerateArray());
        Assert.Equal(0, before.GetProperty("myOpenSections").GetInt32());

        // On the care team and with an evaluation started, the teacher has one open section.
        await StudentDiagnosisTests.ConfirmedAsync(ahmed, w.StudentA, w.Adhd);
        await PostAsync(ahmed, $"students/{w.StudentA}/care-team", new { userId = w.School.Noura, disciplineId = w.Metrics.Discipline("SubjectTeacher") });
        JsonElement types = await GetAsync(ahmed, $"{Dx}/evaluation-types");
        Guid initial = types.EnumerateArray().Single(t => t.GetProperty("code").GetString() == "INITIAL").GetProperty("id").GetGuid();
        await PostAsync(ahmed, $"students/{w.StudentA}/evaluations", new { typeId = initial });

        JsonElement after = await GetAsync(noura, "/api/v1/diagnosis/home");
        Assert.Equal(1, after.GetProperty("myOpenSections").GetInt32());
        Assert.Equal(1, after.GetProperty("careTeamStudents").GetInt32());
        Assert.Empty(after.GetProperty("toDecide").EnumerateArray());
        Assert.Empty(after.GetProperty("branches").EnumerateArray());

        JsonElement adminAfter = await GetAsync(ahmed, "/api/v1/diagnosis/home");
        Assert.Equal(1, Branch(adminAfter, Riyadh).GetProperty("inProgress").GetInt32());
        Assert.Equal(JsonValueKind.Null, adminAfter.GetProperty("careTeamStudents").ValueKind);
    }
}
