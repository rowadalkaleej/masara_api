using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Teachers;

/// <summary>Teachers plan T2: a teacher is a user with the teaching role in the branch, plus subjects and grades.</summary>
public sealed class TeacherSpecializationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";

    private static async Task<JsonElement> PostAsync(HttpClient client, string url, object? body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private sealed record Defs(Guid Math, Guid Science, Guid Arabic, Guid Grade1, Guid Grade2, Guid Speech);

    private static async Task<Defs> DefinitionsAsync(HttpClient ahmed)
    {
        Guid stage = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "PRIMARY", nameAr = "الابتدائية", nameEn = "Primary" }));
        Guid g1 = Id(await PostAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage }));
        Guid g2 = Id(await PostAsync(ahmed, $"{Api}/grades", new { code = "G2", nameAr = "الثاني", nameEn = "Grade 2", parentId = stage }));
        Guid math = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" }));
        Guid science = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "SCI", nameAr = "العلوم", nameEn = "Science" }));
        Guid arabic = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "AR", nameAr = "اللغة العربية", nameEn = "Arabic" }));
        Guid speech = Id(await PostAsync(ahmed, "/api/v1/catalog/specializations", new { code = "SLP", nameAr = "تخاطب", nameEn = "Speech therapy" }));
        return new Defs(math, science, arabic, g1, g2, speech);
    }

    private static object Noura(Defs d, string email = "noura@demo.masara.local", Guid[]? otherBranches = null, string code = "T-100") => new
    {
        person = new { fullName = "نورة السالم", email, fullNameEn = "Noura Alsalem", gender = "Female", employeeCode = code },
        specialization = new { subjectIds = new[] { d.Math, d.Science }, primarySubjectId = d.Math, gradeIds = new[] { d.Grade1, d.Grade2 }, specializationIds = new[] { d.Speech } },
        otherBranchIds = otherBranches,
        sendInvitation = false,
    };

    [Fact]
    public async Task CreatingATeacher_MakesOneUserWithTheTeacherRoleAndTheSpecialization()
    {
        using HttpClient ahmed = await AhmedAsync();
        Defs d = await DefinitionsAsync(ahmed);

        HttpResponseMessage created = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"), Noura(d));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        JsonElement noura = await created.ReadAsync<JsonElement>();
        Guid id = noura.GetProperty("userId").GetGuid();
        Assert.False(string.IsNullOrEmpty(noura.GetProperty("temporaryPassword").GetString()));
        Assert.Equal(d.Math, noura.GetProperty("primarySubjectId").GetGuid());
        Assert.Equal(["MATH", "SCI"], noura.GetProperty("subjects").EnumerateArray().Select(s => s.GetProperty("code").GetString()).Order());
        Assert.Equal(2, noura.GetProperty("grades").GetArrayLength());
        Assert.Equal("SLP", noura.GetProperty("specializations")[0].GetProperty("code").GetString());
        Assert.Equal([Riyadh], noura.GetProperty("branchIds").EnumerateArray().Select(b => b.GetGuid()));

        // She holds the Teacher role in Riyadh and the profile fields reached the user.
        JsonElement user = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/users/{id}"))).ReadAsync<JsonElement>();
        Assert.Equal("T-100", user.GetProperty("profile").GetProperty("employeeCode").GetString());
        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.user_role_assignments a join identity.roles r on r.\"Id\" = a.\"RoleId\" where a.\"UserId\" = @id and r.\"SystemKey\" = 'teacher'",
            ("id", id)));

        // The list, the details and the picker show her; the grade-and-subject picker puts her first.
        JsonElement list = await (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers?subjectId={d.Math}"))).ReadAsync<JsonElement>();
        JsonElement row = list.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(id, row.GetProperty("userId").GetGuid());
        Assert.Equal(0, row.GetProperty("runningAssignments").GetInt32());
        Assert.Empty((await (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers?subjectId={d.Arabic}"))).ReadAsync<JsonElement>())
            .GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{id}"))).StatusCode);
        JsonElement lookup = await (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/lookup?gradeId={d.Grade1}&subjectId={d.Math}"))).ReadAsync<JsonElement>();
        Assert.True(lookup.EnumerateArray().Single(o => o.GetProperty("userId").GetGuid() == id).GetProperty("isSpecialized").GetBoolean());

        // The same email again is refused; the specialization needs a subject and a grade.
        HttpResponseMessage again = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"), Noura(d));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("education.teachers.already_teacher", await again.CodeAsync());
        HttpResponseMessage empty = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"), new
        {
            person = new { fullName = "فهد", email = "fahad@demo.masara.local" },
            specialization = new { subjectIds = new[] { d.Math } },
            sendInvitation = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("education.teachers.specialization_required", await empty.CodeAsync());

        // Every change of the specialization is in the audit.
        Assert.True(await Factory.ScalarAsync<long>("select count(*) from shared.audit_logs where entity_name = 'TeacherSubject'") >= 2);
    }

    [Fact]
    public async Task AnExistingUser_BecomesATeacherWithoutADuplicateAccount()
    {
        using HttpClient ahmed = await AhmedAsync();
        Defs d = await DefinitionsAsync(ahmed);
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);

        // Sara manages Riyadh and teaches in Jeddah: adding her as a Riyadh teacher reuses her account.
        JsonElement teacher = await PostAsync(ahmed, $"{Api}/branches/{Riyadh}/teachers", new
        {
            person = new { fullName = "سارة", email = ApiFactory.Sara },
            specialization = new { subjectIds = new[] { d.Arabic }, gradeIds = new[] { d.Grade1 } },
            sendInvitation = false,
        });
        Assert.Equal(sara, teacher.GetProperty("userId").GetGuid());
        Assert.Equal(JsonValueKind.Null, teacher.GetProperty("temporaryPassword").ValueKind);
        Assert.Equal(new[] { Jeddah, Riyadh }.Order(), teacher.GetProperty("branchIds").EnumerateArray().Select(b => b.GetGuid()).Order());
        Assert.Equal(1L, await Factory.ScalarAsync<long>("select count(*) from identity.users where lower(\"Email\") = lower(@e)", ("e", ApiFactory.Sara)));
    }

    [Fact]
    public async Task InactiveSubjectsCannotBeAdded_AndOneDeactivatedLaterStaysListed()
    {
        using HttpClient ahmed = await AhmedAsync();
        Defs d = await DefinitionsAsync(ahmed);
        await PostAsync(ahmed, $"{Api}/subjects/{d.Arabic}/deactivate", null, HttpStatusCode.OK);

        HttpResponseMessage inactive = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"), new
        {
            person = new { fullName = "هدى", email = "huda@demo.masara.local" },
            specialization = new { subjectIds = new[] { d.Arabic }, gradeIds = new[] { d.Grade1 } },
            sendInvitation = false,
        });
        Assert.Equal(HttpStatusCode.Conflict, inactive.StatusCode);
        Assert.Equal("education.teachers.subject_invalid", await inactive.CodeAsync());

        // A grade id where a subject is expected is refused too.
        HttpResponseMessage wrongType = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"), new
        {
            person = new { fullName = "هدى", email = "huda@demo.masara.local" },
            specialization = new { subjectIds = new[] { d.Grade1 }, gradeIds = new[] { d.Grade1 } },
            sendInvitation = false,
        });
        Assert.Equal("education.teachers.subject_invalid", await wrongType.CodeAsync());

        Guid noura = (await PostAsync(ahmed, $"{Api}/branches/{Riyadh}/teachers", Noura(d))).GetProperty("userId").GetGuid();
        await PostAsync(ahmed, $"{Api}/subjects/{d.Science}/deactivate", null, HttpStatusCode.OK);
        JsonElement details = await (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{noura}"))).ReadAsync<JsonElement>();
        Assert.False(details.GetProperty("subjects").EnumerateArray().Single(s => s.GetProperty("code").GetString() == "SCI").GetProperty("isActive").GetBoolean());

        // The usage of the subject counts its teachers, so it cannot be deleted.
        HttpResponseMessage delete = await ahmed.DeleteAsync(TestApi.Url($"{Api}/subjects/{d.Science}"));
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);

        // A full replace of the specialization; the primary subject must be one of the subjects.
        HttpResponseMessage badPrimary = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{noura}/specialization"),
            new { subjectIds = new[] { d.Math }, primarySubjectId = d.Science, gradeIds = new[] { d.Grade1 } });
        Assert.Equal("education.teachers.primary_subject_invalid", await badPrimary.CodeAsync());
        HttpResponseMessage replaced = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{noura}/specialization"),
            new { subjectIds = new[] { d.Math }, gradeIds = new[] { d.Grade2 } });
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        JsonElement after = await replaced.ReadAsync<JsonElement>();
        Assert.Equal(d.Math, after.GetProperty("primarySubjectId").GetGuid());
        Assert.Equal("G2", after.GetProperty("grades").EnumerateArray().Single().GetProperty("code").GetString());
        Assert.Equal(0, after.GetProperty("specializations").GetArrayLength());
    }

    [Fact]
    public async Task OnlyTeachersOfTheBranchAreListed_AndManagersStayInTheirBranches()
    {
        using HttpClient ahmed = await AhmedAsync();
        Defs d = await DefinitionsAsync(ahmed);
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);
        Guid ahmedId = await Factory.UserIdAsync(ApiFactory.Ahmed);

        // Sara holds the Teacher role in Jeddah only; the organization administrator holds every code but is no teacher.
        JsonElement jeddah = await (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Jeddah}/teachers"))).ReadAsync<JsonElement>();
        Assert.Contains(sara, jeddah.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("userId").GetGuid()));
        JsonElement riyadh = await (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"))).ReadAsync<JsonElement>();
        Guid[] riyadhIds = [.. riyadh.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("userId").GetGuid())];
        Assert.DoesNotContain(sara, riyadhIds);
        Assert.DoesNotContain(ahmedId, riyadhIds);
        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{sara}"))).StatusCode);

        // A Jeddah-only teacher is not found through Riyadh.
        Guid noura = (await PostAsync(ahmed, $"{Api}/branches/{Jeddah}/teachers", Noura(d))).GetProperty("userId").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{noura}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers/{noura}/specialization"),
            new { subjectIds = new[] { d.Math }, gradeIds = new[] { d.Grade1 } })).StatusCode);

        // The Riyadh manager creates teachers in Riyadh, not in Jeddah.
        using HttpClient manager = await SaraAsync();
        HttpResponseMessage outside = await manager.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"),
            Noura(d, "fahad@demo.masara.local", [Jeddah], "T-200"));
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        Assert.Equal("identity.delegation.exceeds_scope", await outside.CodeAsync());
        await PostAsync(manager, $"{Api}/branches/{Riyadh}/teachers", new
        {
            person = new { fullName = "فهد", email = "fahad@demo.masara.local" },
            specialization = new { subjectIds = new[] { d.Math }, gradeIds = new[] { d.Grade1 } },
            sendInvitation = false,
        });
        Assert.NotEqual(HttpStatusCode.OK, (await manager.GetAsync(TestApi.Url($"{Api}/branches/{Jeddah}/teachers"))).StatusCode);
    }
}
