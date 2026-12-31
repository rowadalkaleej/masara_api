using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Students plan ST5: the subject scale (S15), score sheets by permission (S16), the three layouts (S14),
/// approval before parents see results, and year results. All values are made up.</summary>
public sealed class ScoreTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Sheets = "/api/v1/students/score-sheets";

    private static Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected = HttpStatusCode.OK, uint? version = null) =>
        SchoolWorld.SendAsync(client, method, url, body, expected, version);

    private static uint Version(JsonElement item) => item.GetProperty("version").GetUInt32();

    [Fact]
    public async Task SubjectScale_ComponentsMustAddUpToTheMaximum()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        string url = $"/api/v1/education/grade-subjects/{w.G1Math}/scale";

        JsonElement initial = await SendAsync(ahmed, HttpMethod.Get, url, null);
        Assert.Equal(100m, initial.GetProperty("maxMark").GetDecimal());
        Assert.Equal("TermAverages", initial.GetProperty("effectiveLayout").GetString());

        HttpResponseMessage wrong = await ahmed.PutAsJsonAsync(TestApi.Url(url), new
        {
            maxMark = 100, passMark = 60, components = new[] { new { termSequence = 1, nameAr = "ف1", nameEn = "T1", maxMark = 30 } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        JsonElement set = await SendAsync(ahmed, HttpMethod.Put, url, new
        {
            maxMark = 100, passMark = 60, creditHours = 1.5, resultLayout = "WeightedMarks",
            components = new[] { new { termSequence = 3, nameAr = "نهائي", nameEn = "Final", maxMark = 100 } },
        });
        Assert.Equal("WeightedMarks", set.GetProperty("effectiveLayout").GetString());
        Assert.Equal(1.5m, set.GetProperty("creditHours").GetDecimal());

        // The grade's layout applies when the subject has none (G4).
        await SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grades/{w.G1}", new
        {
            nameAr = "الأول", nameEn = "Grade 1", parentId = (await SendAsync(ahmed, HttpMethod.Get, $"/api/v1/education/grades/{w.G1}", null)).GetProperty("parentId").GetGuid(),
            attributes = new { resultLayout = "MasteryLevels" },
        });
        JsonElement science = await SendAsync(ahmed, HttpMethod.Get, $"/api/v1/education/grade-subjects/{w.G1Science}/scale", null);
        Assert.Equal("MasteryLevels", science.GetProperty("effectiveLayout").GetString());
    }

    [Fact]
    public async Task TeacherEntersOwnSubject_ApproverPublishes_ParentSeesOnlyPublished()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        // Math: layout A, 30 / 30 / 40. Science: mastery levels (layout C).
        await SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Math}/scale", new
        {
            maxMark = 100, passMark = 60, creditHours = 1,
            components = new[]
            {
                new { termSequence = 1, nameAr = "الفصل الأول", nameEn = "Term 1", maxMark = 30 },
                new { termSequence = 2, nameAr = "الفصل الثاني", nameEn = "Term 2", maxMark = 30 },
                new { termSequence = 3, nameAr = "الفصل الثالث", nameEn = "Term 3", maxMark = 40 },
            },
        });
        await SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Science}/scale",
            new { maxMark = 100, passMark = 60, resultLayout = "MasteryLevels" });

        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid first = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1400000001")).GetProperty("id").GetGuid();
        Guid second = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1400000002", "فهد")).GetProperty("id").GetGuid();
        Guid e1 = (await SendAsync(sara, HttpMethod.Post, $"{Students}/{first}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA },
            HttpStatusCode.Created)).GetProperty("id").GetGuid();
        Guid e2 = (await SendAsync(sara, HttpMethod.Post, $"{Students}/{second}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA },
            HttpStatusCode.Created)).GetProperty("id").GetGuid();

        // Noura sees nothing until she teaches Math in 1A, then only Math.
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Sheets}/subjects?groupId={w.GroupA}&termId={w.T2}"))).StatusCode);
        await SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, groupId = w.GroupA, role = "Lead",
        }, HttpStatusCode.Created);
        JsonElement subjects = await SendAsync(noura, HttpMethod.Get, $"{Sheets}/subjects?groupId={w.GroupA}&termId={w.T2}", null);
        Assert.Equal(w.G1Math, subjects.EnumerateArray().Single().GetProperty("scale").GetProperty("gradeSubjectId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound,
            (await noura.GetAsync(TestApi.Url($"{Sheets}?groupId={w.GroupA}&termId={w.T2}&gradeSubjectId={w.G1Science}&period=1"))).StatusCode);

        string mathSheet = $"{Sheets}?groupId={w.GroupA}&termId={w.T2}&gradeSubjectId={w.G1Math}";
        JsonElement sheet = await SendAsync(noura, HttpMethod.Get, mathSheet, null);
        Assert.True(sheet.GetProperty("canEnter").GetBoolean());
        Assert.False(sheet.GetProperty("canApprove").GetBoolean());
        Guid t2Component = sheet.GetProperty("components").EnumerateArray().Single().GetProperty("id").GetGuid();
        Assert.Equal(2, sheet.GetProperty("rows").GetArrayLength());

        object Sheet(params object[] entries) => new { groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math, entries };
        HttpResponseMessage tooHigh = await noura.PutAsJsonAsync(TestApi.Url(Sheets), Sheet(new { enrolmentId = e1, componentId = t2Component, mark = 31 }));
        Assert.Equal(HttpStatusCode.BadRequest, tooHigh.StatusCode);
        JsonElement saved = await SendAsync(noura, HttpMethod.Put, Sheets, Sheet(
            new { enrolmentId = e1, componentId = t2Component, mark = 27.5 },
            new { enrolmentId = e2, componentId = t2Component, isAbsent = true }));
        JsonElement row1 = saved.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("enrolmentId").GetGuid() == e1);
        Assert.Equal(27.5m, row1.GetProperty("marks")[0].GetProperty("mark").GetDecimal());
        Assert.Equal("Draft", row1.GetProperty("marks")[0].GetProperty("status").GetString());

        object Ref() => new { groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math };
        JsonElement submitted = await SendAsync(noura, HttpMethod.Post, $"{Sheets}/submit", Ref());
        Assert.All(submitted.GetProperty("rows").EnumerateArray(), r => Assert.Equal("Submitted", r.GetProperty("marks")[0].GetProperty("status").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await noura.PostAsJsonAsync(TestApi.Url($"{Sheets}/approve"), Ref())).StatusCode);

        // The approver approves and publishes; the teacher can no longer change an approved mark.
        await SendAsync(sara, HttpMethod.Post, $"{Sheets}/approve", Ref());
        await SendAsync(sara, HttpMethod.Post, $"{Sheets}/publish", Ref());
        HttpResponseMessage locked = await noura.PutAsJsonAsync(TestApi.Url(Sheets), Sheet(new { enrolmentId = e1, componentId = t2Component, mark = 20 }));
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        Assert.Equal("students.scores.not_allowed", await locked.CodeAsync());

        // Science: a mastery level for period 1, not published.
        JsonElement levels = await SendAsync(sara, HttpMethod.Get, $"{Students}/lists/mastery-levels", null);
        Guid outstanding = levels.EnumerateArray().Single(l => l.GetProperty("code").GetString() == "outstanding").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await sara.GetAsync(TestApi.Url($"{Sheets}?groupId={w.GroupA}&termId={w.T2}&gradeSubjectId={w.G1Science}"))).StatusCode);
        await SendAsync(sara, HttpMethod.Put, Sheets, new
        {
            groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Science, period = 1, entries = new[] { new { enrolmentId = e1, masteryLevelId = outstanding } },
        });

        // Review fix: once marks exist the parts of the scale that decide results are locked; names and the pass mark
        // still change.
        JsonElement mathScale = await SendAsync(ahmed, HttpMethod.Get, $"/api/v1/education/grade-subjects/{w.G1Math}/scale", null);
        object[] Components(int t2Max, int t3Max, string t2Name) =>
        [
            .. mathScale.GetProperty("components").EnumerateArray().Select(c => (object)new
            {
                id = c.GetProperty("id").GetGuid(),
                termSequence = c.GetProperty("termSequence").GetInt32(),
                nameAr = c.GetProperty("termSequence").GetInt32() == 2 ? t2Name : c.GetProperty("nameAr").GetString(),
                nameEn = c.GetProperty("nameEn").GetString(),
                maxMark = c.GetProperty("termSequence").GetInt32() switch { 2 => t2Max, 3 => t3Max, _ => 30 },
            }),
        ];
        HttpResponseMessage reshaped = await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/education/grade-subjects/{w.G1Math}/scale"),
            new { maxMark = 100, passMark = 60, creditHours = 1, components = Components(20, 50, "الفصل الثاني") });
        Assert.Equal(HttpStatusCode.Conflict, reshaped.StatusCode);
        Assert.Equal("education.grade_subjects.scale_in_use", await reshaped.CodeAsync());
        HttpResponseMessage dropped = await ahmed.PutAsJsonAsync(TestApi.Url($"/api/v1/education/grade-subjects/{w.G1Math}/scale"),
            new { maxMark = 100, passMark = 60, creditHours = 1, components = Array.Empty<object>() });
        Assert.Equal("education.grade_subjects.scale_in_use", await dropped.CodeAsync());
        JsonElement renamed = await SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Math}/scale",
            new { maxMark = 100, passMark = 50, creditHours = 1, components = Components(30, 40, "الفصل الثاني (معدل)") });
        Assert.Equal(50m, renamed.GetProperty("passMark").GetDecimal());
        await SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Math}/scale",
            new { maxMark = 100, passMark = 60, creditHours = 1, components = Components(30, 40, "الفصل الثاني") });

        // Review fix: the group's results in one call, the same as each student's own.
        JsonElement groupResults = await SendAsync(sara, HttpMethod.Get, $"{Students}/results/groups/{w.GroupA}", null);
        Assert.Equal(2, groupResults.GetArrayLength());
        JsonElement firstRow = groupResults.EnumerateArray().Single(r => r.GetProperty("studentId").GetGuid() == first);
        Assert.Equal(27.5m, firstRow.GetProperty("year").GetProperty("subjects").EnumerateArray()
            .Single(s => s.GetProperty("gradeSubjectId").GetGuid() == w.G1Math).GetProperty("mark").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Students}/results/groups/{w.GroupA}"))).StatusCode);

        // Results for staff: everything, with the calculation; the year result is saved, approved and published.
        JsonElement results = (await SendAsync(sara, HttpMethod.Get, $"{Students}/{first}/results", null))[0];
        JsonElement math = results.GetProperty("subjects").EnumerateArray().Single(s => s.GetProperty("gradeSubjectId").GetGuid() == w.G1Math);
        Assert.Equal(3, math.GetProperty("marks").GetArrayLength());
        Assert.Equal(27.5m, math.GetProperty("mark").GetDecimal());
        Assert.False(math.GetProperty("passed").GetBoolean());
        Assert.False(results.GetProperty("calculated").GetProperty("complete").GetBoolean());
        JsonElement science = results.GetProperty("subjects").EnumerateArray().Single(s => s.GetProperty("gradeSubjectId").GetGuid() == w.G1Science);
        Assert.Equal("outstanding", science.GetProperty("levels")[0].GetProperty("code").GetString());

        string yearResult = $"{Students}/enrolments/{e1}/year-result";
        Assert.Equal("students.year_results.not_found",
            await (await sara.PostAsJsonAsync(TestApi.Url($"{yearResult}/approve"), new { })).CodeAsync());
        JsonElement stored = await SendAsync(sara, HttpMethod.Put, yearResult, new { conductMark = 100, generalNote = "ملاحظة" });
        Assert.Equal("Repeat", stored.GetProperty("result").GetString());
        Assert.Equal(27.5m, stored.GetProperty("average").GetDecimal());
        Assert.Equal("students.year_results.not_approved",
            (await SendAsync(sara, HttpMethod.Post, $"{yearResult}/publish", null, HttpStatusCode.Conflict, Version(stored))).GetProperty("code").GetString());
        JsonElement approved = await SendAsync(sara, HttpMethod.Post, $"{yearResult}/approve", null, version: Version(stored));
        Assert.NotNull((await SendAsync(sara, HttpMethod.Post, $"{yearResult}/publish", null, version: Version(approved))).GetProperty("publishedAt").GetString());

        // The parent sees the published Math mark and the year result, not the unpublished Science level.
        await FamilyTests.AddGuardianAsync(sara, first,
            new { parent = FamilyTests.Father("1000000201", "0505550201", "p201@parents.test"), link = new { relation = "Father", hasAccess = true } });
        using HttpClient parent = await ParentAsync(Factory, "p201@parents.test", "0505550201");
        JsonElement mine = (await SendAsync(parent, HttpMethod.Get, $"{Students}/my-children/{first}/results", null))[0];
        JsonElement myMath = mine.GetProperty("subjects").EnumerateArray().Single(s => s.GetProperty("gradeSubjectId").GetGuid() == w.G1Math);
        Assert.Equal(27.5m, myMath.GetProperty("marks").EnumerateArray().Single(m => m.GetProperty("termSequence").GetInt32() == 2).GetProperty("mark").GetDecimal());
        JsonElement myScience = mine.GetProperty("subjects").EnumerateArray().Single(s => s.GetProperty("gradeSubjectId").GetGuid() == w.G1Science);
        Assert.Equal(0, myScience.GetProperty("levels").GetArrayLength());
        Assert.Equal("Repeat", mine.GetProperty("result").GetProperty("result").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync(TestApi.Url($"{Students}/my-children/{second}/results"))).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await parent.GetAsync(TestApi.Url($"{Students}/{first}/results"))).StatusCode);
    }

    [Fact]
    public async Task AYearResultThatSomebodySavedMeanwhile_IsNotOverwritten()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        string yearResult = await EnrolledYearResultAsync(ahmed);
        JsonElement first = await SendAsync(sara, HttpMethod.Put, yearResult, new { conductMark = 100 });

        // Ahmed opened the dialog before that, when there was no result, so he sends no version.
        await AssertRefusedAsync(HttpStatusCode.Conflict, "common.concurrency_conflict", ahmed.PutAsJsonAsync(TestApi.Url(yearResult), new { conductMark = 50 }));

        JsonElement corrected = await SendAsync(ahmed, HttpMethod.Put, yearResult, new { conductMark = 50 }, version: Version(first));
        Assert.Equal(50m, corrected.GetProperty("conductMark").GetDecimal());

        // Sara still has the version of her own save.
        await AssertConflictAsync(sara, HttpMethod.Put, yearResult, new { conductMark = 90 }, Version(first));
        JsonElement approved = await SendAsync(sara, HttpMethod.Post, $"{yearResult}/approve", null, version: Version(corrected));
        Assert.Equal(50m, approved.GetProperty("conductMark").GetDecimal());
    }

    [Fact]
    public async Task AYearResultThatSomebodyChangedMeanwhile_IsNeitherApprovedNorPublished()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        string yearResult = await EnrolledYearResultAsync(ahmed);
        JsonElement seen = await SendAsync(sara, HttpMethod.Put, yearResult, new { conductMark = 100 });
        JsonElement changed = await SendAsync(ahmed, HttpMethod.Put, yearResult, new { conductMark = 50 }, version: Version(seen));

        await AssertConflictAsync(sara, HttpMethod.Post, $"{yearResult}/approve", null, Version(seen));
        await AssertConflictAsync(sara, HttpMethod.Post, $"{yearResult}/approve", null, null);
        JsonElement approved = await SendAsync(sara, HttpMethod.Post, $"{yearResult}/approve", null, version: Version(changed));
        Assert.Equal(("Approved", 50m), (approved.GetProperty("status").GetString(), approved.GetProperty("conductMark").GetDecimal()));

        JsonElement corrected = await SendAsync(ahmed, HttpMethod.Put, yearResult, new { conductMark = 60 }, version: Version(approved));
        await AssertConflictAsync(sara, HttpMethod.Post, $"{yearResult}/publish", null, Version(approved));
        await AssertConflictAsync(sara, HttpMethod.Post, $"{yearResult}/publish", null, null);
        JsonElement published = await SendAsync(sara, HttpMethod.Post, $"{yearResult}/publish", null, version: Version(corrected));
        Assert.NotEqual(JsonValueKind.Null, published.GetProperty("publishedAt").ValueKind);
        Assert.Equal(60m, published.GetProperty("conductMark").GetDecimal());
    }

    private static async Task AssertConflictAsync(HttpClient client, HttpMethod method, string url, object? body, uint? version) =>
        Assert.Equal("common.concurrency_conflict", (await SendAsync(client, method, url, body, HttpStatusCode.Conflict, version)).GetProperty("code").GetString());

    /// <summary>Both find no result. The database lets one of them in, whichever comes first.</summary>
    [Fact]
    public async Task OfTwoFirstSavesOfAYearResultAtTheSameMoment_OneIsRefusedAsAConflict()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        string yearResult = await EnrolledYearResultAsync(ahmed);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.year_results in share mode", [],
            () => sara.PutAsJsonAsync(TestApi.Url(yearResult), new { conductMark = 100 }),
            () => ahmed.PutAsJsonAsync(TestApi.Url(yearResult), new { conductMark = 50 }));

        int saved = Array.FindIndex(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.True(saved >= 0, "Neither was saved.");
        await AssertRefusedAsync(HttpStatusCode.Conflict, "common.concurrency_conflict", Task.FromResult(responses[1 - saved]));
        uint version = Version(await responses[saved].ReadAsync<JsonElement>());
        JsonElement approved = await SendAsync(sara, HttpMethod.Post, $"{yearResult}/approve", null, version: version);
        Assert.Equal(saved == 0 ? 100m : 50m, approved.GetProperty("conductMark").GetDecimal());
    }

    /// <summary>The route of the year result of a student in 1A.</summary>
    private async Task<string> EnrolledYearResultAsync(HttpClient ahmed)
    {
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1400000001")).GetProperty("id").GetGuid();
        JsonElement enrolment = await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA }, HttpStatusCode.Created);
        return $"{Students}/enrolments/{enrolment.GetProperty("id").GetGuid()}/year-result";
    }

    [Fact]
    public async Task AnAssignmentWithoutAGroup_CoversEveryGroupOfTheGrade()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Science, role = "Lead",
        }, HttpStatusCode.Created);

        // S-AC-18: no group on the assignment, so Noura enters Science in 1A and 1B, and still not Math.
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        foreach (Guid group in new[] { w.GroupA, w.GroupB })
        {
            JsonElement subjects = await SendAsync(noura, HttpMethod.Get, $"{Sheets}/subjects?groupId={group}&termId={w.T2}", null);
            JsonElement only = subjects.EnumerateArray().Single();
            Assert.Equal(w.G1Science, only.GetProperty("scale").GetProperty("gradeSubjectId").GetGuid());
            Assert.True(only.GetProperty("canEnter").GetBoolean());
        }
    }

    /// <summary>Signs in a guardian who was invited, setting their password first.</summary>
    internal static async Task<HttpClient> ParentAsync(ApiFactory factory, string email, string phone)
    {
        const string password = "Parent#2026-pass";
        string token = await factory.Emails.WaitForTokenAsync(email);
        HttpClient anonymous = factory.CreateClient();
        await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword = password });
        HttpResponseMessage login = await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/login/phone"), new { phone, password });
        JsonElement body = await login.ReadAsync<JsonElement>();
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        return client;
    }
}
