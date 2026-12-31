using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Home;

/// <summary>Role dashboards plan A6: each home part shows only what the caller's roles reach. Made-up data.</summary>
public sealed class HomeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private static readonly string[] OnlyApproves = ["students.results.approve"];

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
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        // One student in group 1A, which Noura teaches Math, and one in group 1B.
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid first = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1700000001")).GetProperty("id").GetGuid();
        Guid second = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1700000002", "فهد")).GetProperty("id").GetGuid();
        foreach ((Guid student, Guid group) in new[] { (first, school.GroupA), (second, school.GroupB) })
        {
            await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"/api/v1/students/{student}/enrolments",
                new { academicYearId = school.Year, gradeId = school.G1, groupId = group, programId = school.Program }, HttpStatusCode.Created);
        }

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead",
        }, HttpStatusCode.Created);
        using HttpClient noura = await school.NouraAsync(Factory, Riyadh);

        // Organization administrator: every branch, with approval counts.
        JsonElement org = await GetAsync(ahmed, "/api/v1/students/home");
        Assert.Contains(Riyadh, BranchIds(org));
        Assert.Contains(Jeddah, BranchIds(org));
        Assert.Equal(2, Branch(org, Riyadh).GetProperty("active").GetInt32() + Branch(org, Riyadh).GetProperty("applicants").GetInt32());
        Assert.Equal(0, Branch(org, Riyadh).GetProperty("sheetsToApprove").GetInt32());
        Assert.Contains(org.GetProperty("grades").EnumerateArray(),
            g => g.GetProperty("branchId").GetGuid() == Riyadh && g.GetProperty("gradeId").GetGuid() == school.G1 && g.GetProperty("students").GetInt32() == 2);

        // Branch manager of Riyadh (teacher in Jeddah): Riyadh only.
        JsonElement manager = await GetAsync(sara, "/api/v1/students/home");
        Assert.Equal([Riyadh], BranchIds(manager));

        // Teacher: no branch counts; her taught student and her Math sheet with no marks yet.
        JsonElement teacher = await GetAsync(noura, "/api/v1/students/home");
        Assert.Empty(teacher.GetProperty("branches").EnumerateArray());
        Assert.Empty(teacher.GetProperty("grades").EnumerateArray());
        Assert.Equal(1, teacher.GetProperty("myStudents").GetInt32());
        JsonElement sheet = Assert.Single(teacher.GetProperty("teaching").EnumerateArray());
        Assert.Equal(school.G1Math, sheet.GetProperty("gradeSubjectId").GetGuid());
        Assert.Equal(school.GroupA, sheet.GetProperty("groupId").GetGuid());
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

    /// <summary>A year result waits from its first save until it is approved, in the branch where the student is in that year.</summary>
    [Fact]
    public async Task YearResultsToApprove_GoUpWithASave_FollowATransfer_AndGoDownWithAnApproval()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (Guid student, string result) = await EnrolledAsync(ahmed, school, "1700000001");
        Assert.Equal((0, 0), await WaitingAsync(ahmed));

        JsonElement saved = await SchoolWorld.SendAsync(sara, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        Assert.Equal("Draft", saved.GetProperty("status").GetString());
        Assert.Equal((1, 0), await WaitingAsync(ahmed));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ, fromTermId = school.T3 }, HttpStatusCode.OK);
        Assert.Equal((0, 1), await WaitingAsync(ahmed));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{result}/approve", null, HttpStatusCode.OK, saved.GetProperty("version").GetUInt32());
        Assert.Equal((0, 0), await WaitingAsync(ahmed));
    }

    [Fact]
    public async Task YearResultsToApprove_AreNotCountedForWhoMayNotApprove()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (_, string result) = await EnrolledAsync(ahmed, school, "1700000001");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        using HttpClient specialist = await StaffAsync(ahmed, "specialist", "specialist", Riyadh);
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);

        Assert.Equal(JsonValueKind.Null, Branch(await GetAsync(specialist, "/api/v1/students/home"), Riyadh).GetProperty("yearResultsToApprove").ValueKind);
        JsonElement home = await GetAsync(manager, "/api/v1/students/home");
        Assert.Equal([Jeddah], BranchIds(home));
        Assert.Equal(0, Branch(home, Jeddah).GetProperty("yearResultsToApprove").GetInt32());
    }

    /// <summary>Two results in 1A and one in 1B: the branch has the sum, and the list says where they are. Who approves without the right to see the students
    /// of the branch has none of it on the home page.</summary>
    [Fact]
    public async Task YearResultsWaiting_SayInWhichYearAndGroupTheyAre()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        foreach ((string idNumber, Guid group) in new[] { ("1700000001", school.GroupB), ("1700000002", school.GroupA), ("1700000003", school.GroupA) })
        {
            (_, string result) = await EnrolledAsync(ahmed, school, idNumber, group);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        }

        using HttpClient specialist = await StaffAsync(ahmed, "specialist", "specialist", Riyadh);
        Guid role = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "معتمد", nameEn = "Approver", level = "branch", permissions = OnlyApproves }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await CreateUserAsync(ahmed, "approver", (role, Riyadh));
        using HttpClient approver = await SignInNewUserAsync("approver", Riyadh);

        JsonElement home = await GetAsync(ahmed, "/api/v1/students/home");
        Assert.Equal([(school.Year, "This year", Riyadh, "1A", 2), (school.Year, "This year", Riyadh, "1B", 1)], home.GetProperty("yearResultsWaiting").EnumerateArray().Select(e => (
            e.GetProperty("academicYearId").GetGuid(), e.GetProperty("yearNameEn").GetString()!, e.GetProperty("branchId").GetGuid(),
            e.GetProperty("groupNameEn").GetString()!, e.GetProperty("count").GetInt32())));
        Assert.Equal(3, Branch(home, Riyadh).GetProperty("yearResultsToApprove").GetInt32());
        Assert.Equal(home.GetProperty("yearResultsWaiting").GetRawText(), (await GetAsync(ahmed, "/api/v1/students/results/waiting")).GetRawText());
        Assert.Empty((await GetAsync(specialist, "/api/v1/students/home")).GetProperty("yearResultsWaiting").EnumerateArray());
        Assert.Empty((await GetAsync(approver, "/api/v1/students/home")).GetProperty("yearResultsWaiting").EnumerateArray());
    }

    /// <summary>In 1A or another group in Riyadh since the first term, with the route of their year result.</summary>
    private async Task<(Guid Student, string Result)> EnrolledAsync(HttpClient ahmed, SchoolWorld school, string idNumber, Guid? group = null)
    {
        Guid student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber)).GetProperty("id").GetGuid();
        JsonElement enrolment = await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = group ?? school.GroupA, startTermId = school.T1 }, HttpStatusCode.Created);
        return (student, $"/api/v1/students/enrolments/{enrolment.GetProperty("id").GetGuid()}/year-result");
    }

    /// <summary>The year results to approve in Riyadh and in Jeddah.</summary>
    private async Task<(int Riyadh, int Jeddah)> WaitingAsync(HttpClient client)
    {
        JsonElement home = await GetAsync(client, "/api/v1/students/home");
        return (Branch(home, Riyadh).GetProperty("yearResultsToApprove").GetInt32(), Branch(home, Jeddah).GetProperty("yearResultsToApprove").GetInt32());
    }
}
