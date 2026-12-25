using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Teachers;

/// <summary>The specialists of a branch and their professional specializations: who holds the Specialist role there, also
/// without being a teacher. Mohamed is a specialist in Riyadh and Dammam, Sara the Branch Manager of Riyadh.</summary>
public sealed class SpecialistSpecializationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";
    private const string Coordinator = "academic_coordinator";

    [Fact]
    public async Task TheAcademicCoordinatorAndTheBranchManager_SetTheSpecializationsOfASpecialist()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed, "SPEECH");
        Guid autism = await SpecializationAsync(ahmed, "AUTISM");
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        using HttpClient nora = await StaffAsync(ahmed, "nora", Coordinator, Riyadh);
        using HttpClient sara = await SaraAsync();

        JsonElement set = await SaveAsync(nora, Riyadh, mohamed, speech);

        Assert.Equal("email employeeCode fullName fullNameEn specializations userId", Properties(set));
        Assert.Equal((mohamed, "Mohamed Al-Otaibi", ApiFactory.Mohamed),
            (set.GetProperty("userId").GetGuid(), set.GetProperty("fullName").GetString(), set.GetProperty("email").GetString()));
        JsonElement held = Assert.Single(set.GetProperty("specializations").EnumerateArray());
        Assert.Equal("code id isActive nameAr nameEn", Properties(held));
        Assert.Equal((speech, "SPEECH", true),
            (held.GetProperty("id").GetGuid(), held.GetProperty("code").GetString(), held.GetProperty("isActive").GetBoolean()));
        Assert.Equal(["SPEECH"], Codes(Assert.Single(await ListAsync(sara, Riyadh))));

        // A save replaces what was there, and an empty list clears it.
        Assert.Equal(["AUTISM"], Codes(await SaveAsync(sara, Riyadh, mohamed, autism)));
        Assert.Equal(["AUTISM", "SPEECH"], Codes(await SaveAsync(sara, Riyadh, mohamed, speech, autism)));
        Assert.Empty(Codes(await SaveAsync(nora, Riyadh, mohamed)));
        Assert.Empty(Codes(Assert.Single(await ListAsync(nora, Riyadh))));
    }

    [Fact]
    public async Task TheSpecialistsOfABranch_AreListedByName_AndFoundByNameEnglishNameEmployeeCodeAndEmail()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid basma = await CreateUserAsync(ahmed, "basma", "specialist", Riyadh);
        Guid amal = await CreateUserAsync(ahmed, "amal", "specialist", Riyadh);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/identity/users/{amal}",
            new { fullName = "amal", email = "amal@masara.test", profile = new { fullNameEn = "Therapist One", employeeCode = "SP-700" } }, HttpStatusCode.OK);
        await CreateUserAsync(ahmed, "teacher", "teacher", Riyadh);
        await CreateUserAsync(ahmed, "jeddahs", "specialist", Jeddah);
        Guid gone = await CreateUserAsync(ahmed, "gone", "specialist", Riyadh);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/identity/users/{gone}/deactivate", null, HttpStatusCode.NoContent);
        using HttpClient sara = await SaraAsync();

        Assert.Equal(["Mohamed Al-Otaibi", "amal", "basma"], (await ListAsync(sara, Riyadh)).Select(s => s.GetProperty("fullName").GetString()));
        foreach ((string search, Guid user) in new[] { ("AMA", amal), ("therapist", amal), ("sp-700", amal), ("basma@masara", basma) })
        {
            Assert.Equal(user, Assert.Single(await ListAsync(sara, Riyadh, $"?search={search}")).GetProperty("userId").GetGuid());
        }

        Assert.Empty(await ListAsync(sara, Riyadh, "?search=nobody"));
        JsonElement page = await SchoolWorld.SendAsync(sara, HttpMethod.Get, $"{SpecialistsOf(Riyadh)}?page=2&pageSize=2", null, HttpStatusCode.OK);
        Assert.Equal((3, 2, 2), (page.GetProperty("totalCount").GetInt32(), page.GetProperty("page").GetInt32(), page.GetProperty("pageSize").GetInt32()));
        Assert.Equal(basma, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task ASpecializationThatIsUnknownInactiveOrOfAnotherKind_IsRefused_AndNothingChanges()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed, "SPEECH");
        Guid closed = await SpecializationAsync(ahmed, "CLOSED");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/catalog/specializations/{closed}/deactivate", null, HttpStatusCode.OK);
        Guid subject = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Api}/subjects",
            new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        using HttpClient sara = await SaraAsync();
        await SaveAsync(sara, Riyadh, mohamed, speech);

        foreach (Guid wrong in new[] { Guid.CreateVersion7(), closed, subject })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, "education.teachers.specialization_invalid",
                sara.PutAsJsonAsync(TestApi.Url(SpecializationsOf(Riyadh, mohamed)), new { specializationIds = new[] { speech, wrong } }));
        }

        // Leaving the list out is a mistake of the caller, not a request to clear it.
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "validation.failed", sara.PutAsJsonAsync(TestApi.Url(SpecializationsOf(Riyadh, mohamed)), new { }));
        Assert.Equal(["SPEECH"], Codes(Assert.Single(await ListAsync(sara, Riyadh))));
    }

    [Fact]
    public async Task ThoseOfAnotherBranch_AndPeopleWithoutThePermission_AreRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed, "SPEECH");
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid jeddahs = await CreateUserAsync(ahmed, "jeddahs", "specialist", Jeddah);
        object body = new { specializationIds = new[] { speech } };

        // Holding the permission in one branch opens no other.
        using HttpClient coordinatorOfJeddah = await StaffAsync(ahmed, "coordinator", Coordinator, Jeddah);
        using HttpClient managerOfJeddah = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);
        using HttpClient sara = await SaraAsync();
        foreach ((HttpClient client, Guid branch, Guid user) in new[] { (coordinatorOfJeddah, Riyadh, mohamed), (managerOfJeddah, Riyadh, mohamed), (sara, Jeddah, jeddahs) })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "common.not_found", client.GetAsync(TestApi.Url(SpecialistsOf(branch))));
            await AssertRefusedAsync(HttpStatusCode.NotFound, "common.not_found", client.PutAsJsonAsync(TestApi.Url(SpecializationsOf(branch, user)), body));
        }

        using HttpClient teacher = await StaffAsync(ahmed, "teacher", "teacher", Riyadh);
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        using HttpClient himself = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        foreach (HttpClient client in new[] { teacher, supervisor, himself })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(TestApi.Url(SpecialistsOf(Riyadh)))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(TestApi.Url(SpecializationsOf(Riyadh, mohamed)), body)).StatusCode);
        }

        // Administrative Staff read the list, as they read the teachers, and change nothing.
        using HttpClient staff = await StaffAsync(ahmed, "staff", "administrative_staff", Riyadh);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync(TestApi.Url(SpecializationsOf(Riyadh, mohamed)), body)).StatusCode);
        Assert.Empty(Codes(Assert.Single(await ListAsync(staff, Riyadh))));
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from education.teacher_specializations"));
    }

    [Fact]
    public async Task WhoeverIsNoSpecialistOfTheBranch_IsNotFound()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed, "SPEECH");
        await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1800000001");
        Guid guardian = await Factory.ScalarAsync<Guid>(
            """select a."UserId" from identity.user_role_assignments a join identity.roles r on r."Id" = a."RoleId" where r."SystemKey" = 'parent'""");
        Guid gone = await CreateUserAsync(ahmed, "gone", "specialist", Riyadh);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/identity/users/{gone}/deactivate", null, HttpStatusCode.NoContent);

        // A custom role that is only called like the system one, with what marks a specialist.
        Guid custom = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "أخصائي فرعي", nameEn = "Specialist of the branch", level = "branch", permissions = SpecialistMark }, HttpStatusCode.Created))
            .GetProperty("id").GetGuid();
        Guid called = await CreateUserAsync(ahmed, "called", "administrative_staff", Riyadh);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, called, custom, Riyadh)).StatusCode);
        using HttpClient nora = await StaffAsync(ahmed, "nora", Coordinator, Riyadh);

        foreach (Guid user in new[]
        {
            await CreateUserAsync(ahmed, "teacher", "teacher", Riyadh), guardian, await CreateUserAsync(ahmed, "jeddahs", "specialist", Jeddah),
            gone, called, Guid.CreateVersion7(),
        })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "education.specialists.not_found",
                nora.PutAsJsonAsync(TestApi.Url(SpecializationsOf(Riyadh, user)), new { specializationIds = new[] { speech } }));
        }

        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from education.teacher_specializations"));
    }

    [Fact]
    public async Task SomeoneWhoIsAlsoATeacher_KeepsTheirSubjectsAndGrades_AndEachLinkIsAuditedOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed, "SPEECH");
        Guid autism = await SpecializationAsync(ahmed, "AUTISM");
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        string teacher = $"{Api}/branches/{Riyadh}/teachers/{school.Noura}";
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{teacher}/specialization", new
        {
            subjectIds = new[] { school.Math, school.Science }, primarySubjectId = school.Science, gradeIds = new[] { school.G1, school.G2 }, specializationIds = new[] { speech },
        }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Api}/branches/{Riyadh}/assignments",
            new { userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead" }, HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, school.Noura, await Factory.RoleIdAsync("specialist"), Riyadh)).StatusCode);
        long subjectsAndGrades = await SubjectAndGradeAuditsAsync();
        long announced = await AnnouncedAsync(school.Noura);
        using HttpClient nora = await StaffAsync(ahmed, "coordinator", Coordinator, Riyadh);

        await SaveAsync(nora, Riyadh, school.Noura, speech, autism);
        await SaveAsync(nora, Riyadh, school.Noura, autism);

        JsonElement details = await SchoolWorld.SendAsync(nora, HttpMethod.Get, teacher, null, HttpStatusCode.OK);
        Assert.Equal(school.Science, details.GetProperty("primarySubjectId").GetGuid());
        Assert.Equal(["SCI", "MATH"], details.GetProperty("subjects").EnumerateArray().Select(s => s.GetProperty("code").GetString()));
        Assert.Equal(["G1", "G2"], details.GetProperty("grades").EnumerateArray().Select(g => g.GetProperty("code").GetString()).Order());

        // One set of specializations on both lists.
        Assert.Equal(["AUTISM"], Codes(details));
        Assert.Equal(["AUTISM"], Codes((await ListAsync(nora, Riyadh)).Single(s => s.GetProperty("userId").GetGuid() == school.Noura)));

        JsonElement[] audits = [.. (await SchoolWorld.SendAsync(ahmed, HttpMethod.Get,
            $"/api/v1/audit?entity=TeacherSpecialization&entityId={school.Noura}", null, HttpStatusCode.OK)).GetProperty("items").EnumerateArray()];
        Assert.Equal(["Create ahmed@demo.masara.local", "Create coordinator@masara.test", "Delete coordinator@masara.test"],
            audits.Select(a => $"{a.GetProperty("action").GetString()} {a.GetProperty("userEmail").GetString()}").Order(StringComparer.Ordinal));
        Assert.Equal(subjectsAndGrades, await SubjectAndGradeAuditsAsync());
        Assert.Equal(announced + 2, await AnnouncedAsync(school.Noura));
    }

    [Fact]
    public async Task ASpecialistWithSpecializations_IsStillNoTeacher()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid speech = await SpecializationAsync(ahmed, "SPEECH");
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        using HttpClient sara = await SaraAsync();
        await SaveAsync(sara, Riyadh, mohamed, speech);
        string teachers = $"{Api}/branches/{Riyadh}/teachers";

        JsonElement list = await SchoolWorld.SendAsync(sara, HttpMethod.Get, teachers, null, HttpStatusCode.OK);
        Assert.Equal([school.Noura], list.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("userId").GetGuid()));
        foreach ((string search, int count) in new[] { ("mohamed", 0), ("NOURA@demo", 1) })
        {
            JsonElement searched = await SchoolWorld.SendAsync(sara, HttpMethod.Get, $"{teachers}?search={search}", null, HttpStatusCode.OK);
            Assert.Equal(count, searched.GetProperty("totalCount").GetInt32());
        }

        JsonElement picker = await SchoolWorld.SendAsync(sara, HttpMethod.Get, $"{teachers}/lookup", null, HttpStatusCode.OK);
        Assert.Equal([school.Noura], picker.EnumerateArray().Select(t => t.GetProperty("userId").GetGuid()));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "education.teachers.not_found", sara.GetAsync(TestApi.Url($"{teachers}/{mohamed}")));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "education.teachers.not_found",
            sara.PutAsJsonAsync(TestApi.Url($"{teachers}/{mohamed}/specialization"), new { specializationIds = new[] { speech } }));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.teaching.not_teacher", sara.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/assignments"),
            new { userId = mohamed, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead" }));

        using HttpClient himself = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        Assert.DoesNotContain("education.teaching.assignable", await PermissionsAsync(himself));
    }

    private static readonly string[] SpecialistMark = ["iep.specialists.assignable"];

    private Task<long> SubjectAndGradeAuditsAsync() =>
        Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where entity_name in ('TeacherSubject', 'TeacherGrade')");

    private Task<long> AnnouncedAsync(Guid user) => Factory.ScalarAsync<long>(
        "select count(*) from shared.outbox_messages where type like '%TeacherSpecializationsChanged%' and content::text like '%' || @user || '%'", ("user", user.ToString()));

    private static async Task AssertRefusedAsync(HttpStatusCode status, string code, Task<HttpResponseMessage> request)
    {
        HttpResponseMessage response = await request;
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        Assert.Equal(code, await response.CodeAsync());
    }

    private static string SpecialistsOf(Guid branch) => $"{Api}/branches/{branch}/specialists";

    private static string SpecializationsOf(Guid branch, Guid user) => $"{SpecialistsOf(branch)}/{user}/specializations";

    private static Task<JsonElement> SaveAsync(HttpClient client, Guid branch, Guid user, params Guid[] specializationIds) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, SpecializationsOf(branch, user), new { specializationIds }, HttpStatusCode.OK);

    private static async Task<JsonElement[]> ListAsync(HttpClient client, Guid branch, string query = "") =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{SpecialistsOf(branch)}{query}", null, HttpStatusCode.OK)).GetProperty("items").EnumerateArray()];

    private static async Task<Guid> SpecializationAsync(HttpClient client, string code) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, "/api/v1/catalog/specializations", new { code, nameAr = code, nameEn = code }, HttpStatusCode.Created))
            .GetProperty("id").GetGuid();

    private async Task<HttpClient> StaffAsync(HttpClient ahmed, string name, string role, Guid branch)
    {
        await CreateUserAsync(ahmed, name, role, branch);
        return await SignInNewUserAsync(name, branch);
    }

    private static string[] Codes(JsonElement specialist) =>
        [.. specialist.GetProperty("specializations").EnumerateArray().Select(s => s.GetProperty("code").GetString()!)];

    private static string Properties(JsonElement item) => string.Join(' ', item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
}
