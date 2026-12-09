using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST3: enrolment in a group (S11), moves, withdrawal, transfer and the teacher's view (S16).</summary>
public sealed class EnrolmentTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

    private static Task<JsonElement> PostAsync(HttpClient client, string url, object body, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, url, body, expected);

    private static async Task<string?> RefusedAsync(HttpClient client, string url, object body, HttpStatusCode expected = HttpStatusCode.Conflict)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.CodeAsync();
    }

    [Fact]
    public async Task EnrolInAGroup_MoveKeepsHistory_AndWithdraw()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid student = (await StudentFileTests.RegisterAsync(sara, Riyadh, StudentFileTests.Student(saudi, "1300000001"))).GetProperty("id").GetGuid();

        // The group is required, of the grade, in the student's branch; the programme must cover the grade.
        Assert.Equal(HttpStatusCode.BadRequest, (await sara.PostAsJsonAsync(TestApi.Url($"{Students}/{student}/enrolments"), new { academicYearId = w.Year, gradeId = w.G1 })).StatusCode);
        Assert.Equal("students.enrolments.group_grade_mismatch", await RefusedAsync(sara, $"{Students}/{student}/enrolments", new { academicYearId = w.Year, gradeId = w.G2, groupId = w.GroupA }));
        Assert.Equal("students.enrolments.group_invalid", await RefusedAsync(sara, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.BadRequest));
        Assert.Equal("students.enrolments.program_invalid", await RefusedAsync(sara, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G2, groupId = w.Group2A, programId = w.Program }, HttpStatusCode.BadRequest));

        JsonElement enrolment = await PostAsync(sara, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, programId = w.Program }, HttpStatusCode.Created);
        Assert.Equal(w.T2, enrolment.GetProperty("startTermId").GetGuid());
        Assert.Equal("الأول أ", enrolment.GetProperty("groupNameAr").GetString());
        Assert.Equal("Active", (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}"))).ReadAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal("students.enrolments.overlap", await RefusedAsync(sara, $"{Students}/{student}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupB }));

        // A move in the first term corrects the row; a later move ends it and starts a new one.
        Guid id = enrolment.GetProperty("id").GetGuid();
        JsonElement corrected = await PostAsync(sara, $"{Students}/enrolments/{id}/move", new { groupId = w.GroupB });
        Assert.Equal(id, corrected.GetProperty("id").GetGuid());
        JsonElement moved = await PostAsync(sara, $"{Students}/enrolments/{id}/move", new { groupId = w.GroupA, fromTermId = w.T3 });
        Assert.NotEqual(id, moved.GetProperty("id").GetGuid());
        JsonElement history = await (await sara.GetAsync(TestApi.Url($"{Students}/{student}/enrolments"))).ReadAsync<JsonElement>();
        JsonElement old = history.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id);
        Assert.Equal("Moved", old.GetProperty("status").GetString());
        Assert.Equal(w.T2, old.GetProperty("endTermId").GetGuid());

        // The list filters by the running enrolment and shows its group.
        JsonElement list = await (await sara.GetAsync(TestApi.Url($"{Students}?branchId={Riyadh}&groupId={w.GroupA}"))).ReadAsync<JsonElement>();
        Assert.Equal("1A", list.GetProperty("items").EnumerateArray().Single().GetProperty("groupNameEn").GetString());

        // Withdrawal ends the running enrolment and the student's status follows.
        Guid running = moved.GetProperty("id").GetGuid();
        JsonElement withdrawn = await PostAsync(sara, $"{Students}/enrolments/{running}/withdraw", new { lastTermId = w.T3 });
        Assert.Equal("Withdrawn", withdrawn.GetProperty("status").GetString());
        Assert.Equal("Withdrawn", (await (await sara.GetAsync(TestApi.Url($"{Students}/{student}"))).ReadAsync<JsonElement>()).GetProperty("status").GetString());
        Assert.Equal("students.enrolments.ended", await RefusedAsync(sara, $"{Students}/enrolments/{running}/withdraw", new { }));

        // Grades used by enrolments are in use.
        HttpResponseMessage removeGrade = await ahmed.DeleteAsync(TestApi.Url($"/api/v1/education/grades/{w.G1}"));
        Assert.NotEqual(HttpStatusCode.NoContent, removeGrade.StatusCode);
    }

    [Fact]
    public async Task TransferNeedsTheOrganizationPermission_AndKeepsHistory()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        Guid student = (await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(saudi, "1300000002"))).GetProperty("id").GetGuid();
        await PostAsync(ahmed, $"{Students}/{student}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId = w.T1 }, HttpStatusCode.Created);

        using HttpClient sara = await SaraAsync();
        Assert.Equal("students.transfer.not_allowed", await RefusedAsync(sara, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ }, HttpStatusCode.Forbidden));

        JsonElement moved = await PostAsync(ahmed, $"{Students}/{student}/transfer", new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ });
        Assert.Equal(Jeddah, moved.GetProperty("branchId").GetGuid());
        Assert.Equal(w.T2, moved.GetProperty("startTermId").GetGuid());
        JsonElement file = await (await ahmed.GetAsync(TestApi.Url($"{Students}/{student}"))).ReadAsync<JsonElement>();
        Assert.Equal(Jeddah, file.GetProperty("branchId").GetGuid());
        JsonElement history = await (await ahmed.GetAsync(TestApi.Url($"{Students}/{student}/enrolments"))).ReadAsync<JsonElement>();
        Assert.Equal(2, history.GetArrayLength());
        Assert.Contains(history.EnumerateArray(), e => e.GetProperty("branchId").GetGuid() == Riyadh && e.GetProperty("status").GetString() == "Moved");

        // Riyadh staff no longer see the student.
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Students}/{student}"))).StatusCode);
    }

    [Fact]
    public async Task ATeacherSeesOnlyTheStudentsOfTheirGroups()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid saudi = await StudentFileTests.SaudiAsync(ahmed);
        Guid inA = (await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(saudi, "1300000003"))).GetProperty("id").GetGuid();
        Guid inB = (await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(saudi, "1300000004", "فهد"))).GetProperty("id").GetGuid();
        await PostAsync(ahmed, $"{Students}/{inA}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA }, HttpStatusCode.Created);
        await PostAsync(ahmed, $"{Students}/{inB}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupB }, HttpStatusCode.Created);
        await PostAsync(ahmed, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, groupId = w.GroupA, role = "Lead",
        }, HttpStatusCode.Created);

        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        HttpResponseMessage assigned = await noura.GetAsync(TestApi.Url($"{Students}/assigned?branchId={Riyadh}"));
        Assert.True(assigned.IsSuccessStatusCode, await assigned.Content.ReadAsStringAsync());
        JsonElement mine = await assigned.ReadAsync<JsonElement>();
        Assert.Equal(inA, mine.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await noura.GetAsync(TestApi.Url($"{Students}/{inA}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Students}/{inB}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Students}?branchId={Riyadh}"))).StatusCode);
    }
}
