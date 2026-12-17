using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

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
        HomeWorld w = await HomeWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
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

    /// <summary>A school (Students' <see cref="SchoolWorld"/>), student A in group 1A (taught Math by Noura) and student
    /// B in group 1B. Made-up data.</summary>
    private sealed record HomeWorld(SchoolWorld School, Guid StudentA, Guid StudentB)
    {
        public static async Task<HomeWorld> CreateAsync(HttpClient ahmed, HttpClient sara, Guid riyadh, Guid jeddah)
        {
            SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, riyadh, jeddah);
            Guid saudi = await StudentFileTests.SaudiAsync(sara);
            Guid a = (await StudentFileTests.RegisterWithGuardianAsync(sara, riyadh, saudi, "1700000001")).GetProperty("id").GetGuid();
            Guid b = (await StudentFileTests.RegisterWithGuardianAsync(sara, riyadh, saudi, "1700000002", "فهد")).GetProperty("id").GetGuid();
            await EnrolAsync(sara, a, school, school.GroupA);
            await EnrolAsync(sara, b, school, school.GroupB);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{riyadh}/assignments", new
            {
                userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead",
            }, HttpStatusCode.Created);
            return new HomeWorld(school, a, b);
        }

        private static async Task EnrolAsync(HttpClient sara, Guid student, SchoolWorld w, Guid group) =>
            await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"/api/v1/students/{student}/enrolments",
                new { academicYearId = w.Year, gradeId = w.G1, groupId = group, programId = w.Program }, HttpStatusCode.Created);
    }
}
