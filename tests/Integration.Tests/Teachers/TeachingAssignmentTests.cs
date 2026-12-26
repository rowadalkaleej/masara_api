using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Teachers;

/// <summary>Teachers plan T3: teaching assignments by term, one lead per slot, coverage and copy.</summary>
public sealed class TeachingAssignmentTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";

    private static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        HttpResponseMessage response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {url}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string url, object body) =>
        (await SendAsync(client, HttpMethod.Post, url, body, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static async Task<string?> RefusedAsync(HttpClient client, string url, object body, HttpStatusCode expected = HttpStatusCode.Conflict)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.CodeAsync();
    }

    private static string D(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A year whose second term is the current one, Grade 1 with Math and Science, Grade 2 with Math,
    /// Riyadh with Grade 1 groups A and B, and three teachers.</summary>
    private sealed record World(
        Guid Year, Guid T1, Guid T2, Guid T3, Guid G1, Guid G2, Guid Math, Guid Science, Guid Art,
        Guid G1Math, Guid G1Science, Guid G2Math, Guid GroupA, Guid GroupB, Guid Noura, Guid Fahad, Guid Huda, string NouraPassword);

    private async Task<World> WorldAsync(HttpClient ahmed)
    {
        Guid stage = await CreateAsync(ahmed, $"{Api}/stages", new { code = "PRI", nameAr = "الابتدائية", nameEn = "Primary" });
        Guid g1 = await CreateAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage });
        Guid g2 = await CreateAsync(ahmed, $"{Api}/grades", new { code = "G2", nameAr = "الثاني", nameEn = "Grade 2", parentId = stage });
        Guid math = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" });
        Guid science = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "SCI", nameAr = "العلوم", nameEn = "Science" });
        Guid art = await CreateAsync(ahmed, $"{Api}/subjects", new { code = "ART", nameAr = "الفنية", nameEn = "Art" });

        Guid year = await CreateAsync(ahmed, $"{Api}/academic-years", new { nameAr = "العام الحالي", nameEn = "This year", startDate = D(-120), endDate = D(200) });
        async Task<Guid> Term(string name, int from, int to) => (await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{year}/terms",
            new { nameAr = name, nameEn = name, startDate = D(from), endDate = D(to) }, HttpStatusCode.OK)).GetProperty("id").GetGuid();
        Guid t1 = await Term("T1", -120, -60);
        Guid t2 = await Term("T2", -50, 60);
        Guid t3 = await Term("T3", 70, 200);

        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t1}",
            new[] { new { subjectId = math, requirement = "Mandatory" }, new { subjectId = science, requirement = "Mandatory" } }, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g1}?termId={t3}", new[] { new { subjectId = art, requirement = "Elective" } }, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{g2}?termId={t1}", new[] { new { subjectId = math, requirement = "Mandatory" } }, HttpStatusCode.OK);
        JsonElement links = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects", null, HttpStatusCode.OK);
        Guid Link(Guid grade, Guid subject) => links.EnumerateArray()
            .Single(l => l.GetProperty("gradeId").GetGuid() == grade && l.GetProperty("subjectId").GetGuid() == subject).GetProperty("id").GetGuid();

        Guid groupA = await CreateAsync(ahmed, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "1A", nameAr = "الأول أ", nameEn = "1A", gradeId = g1 });
        Guid groupB = await CreateAsync(ahmed, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "1B", nameAr = "الأول ب", nameEn = "1B", gradeId = g1 });

        async Task<(Guid Id, string Password)> Teacher(string email, string name, Guid[] subjects, Guid[] grades)
        {
            JsonElement created = await SendAsync(ahmed, HttpMethod.Post, $"{Api}/branches/{Riyadh}/teachers", new
            {
                person = new { fullName = name, email },
                specialization = new { subjectIds = subjects, gradeIds = grades },
                sendInvitation = false,
            }, HttpStatusCode.Created);
            return (created.GetProperty("userId").GetGuid(), created.GetProperty("temporaryPassword").GetString()!);
        }

        (Guid noura, string nouraPassword) = await Teacher("noura@demo.masara.local", "نورة", [math, science], [g1, g2]);
        Guid fahad = (await Teacher("fahad@demo.masara.local", "فهد", [math], [g1])).Id;
        Guid huda = (await Teacher("huda@demo.masara.local", "هدى", [art], [g1])).Id;

        return new World(year, t1, t2, t3, g1, g2, math, science, art, Link(g1, math), Link(g1, science), Link(g2, math), groupA, groupB, noura, fahad, huda, nouraPassword);
    }

    private string Assignments => $"{Api}/branches/{Riyadh}/assignments";

    private static object Subject(World w, Guid user, Guid gradeSubject, Guid? group, string role = "Lead", Guid? start = null) => new
    {
        userId = user, academicYearId = w.Year, kind = "Subject", gradeSubjectId = gradeSubject, groupId = group, role, startTermId = start,
    };

    [Fact]
    public async Task Assignments_FollowTheCurriculumTheSpecializationAndOneLeadPerSlot()
    {
        using HttpClient ahmed = await AhmedAsync();
        World w = await WorldAsync(ahmed);

        // Noura leads Math for 1A from the current term (the default start); Fahad co-teaches it.
        JsonElement saved = await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Math, w.GroupA), HttpStatusCode.Created);
        JsonElement lead = saved.GetProperty("assignment");
        Assert.Equal(w.T2, lead.GetProperty("startTermId").GetGuid());
        Assert.Equal(w.G1, lead.GetProperty("gradeId").GetGuid());
        Assert.Empty(saved.GetProperty("warnings").EnumerateArray());
        Assert.Equal("education.teaching.lead_taken", await RefusedAsync(ahmed, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupA)));
        Assert.Equal("education.teaching.lead_taken", await RefusedAsync(ahmed, Assignments, Subject(w, w.Fahad, w.G1Math, null)));
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupA, "CoTeacher"), HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupB), HttpStatusCode.Created);

        // Refusals: not a teacher, outside the specialization, not in the term, group of another grade.
        Guid ahmedId = await Factory.UserIdAsync(ApiFactory.Ahmed);
        Assert.Equal("education.teaching.not_teacher", await RefusedAsync(ahmed, Assignments, Subject(w, ahmedId, w.G1Math, null)));
        Assert.Equal("education.teaching.outside_specialization", await RefusedAsync(ahmed, Assignments, Subject(w, w.Huda, w.G1Science, w.GroupB)));
        JsonElement links = await SendAsync(ahmed, HttpMethod.Get, $"{Api}/grade-subjects?gradeId={w.G1}&subjectId={w.Art}", null, HttpStatusCode.OK);
        Guid g1Art = links[0].GetProperty("id").GetGuid();
        Assert.Equal("education.teaching.not_in_term", await RefusedAsync(ahmed, Assignments, Subject(w, w.Huda, g1Art, w.GroupB)));
        Assert.Equal("education.teaching.invalid", await RefusedAsync(ahmed, Assignments,
            new { userId = w.Noura, academicYearId = w.Year, kind = "ClassTeacher", gradeSubjectId = w.G1Math }, HttpStatusCode.BadRequest));

        // With the global setting off, outside the specialization is a warning.
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(ahmed, "education.teaching.requireSpecialization/global", false)).StatusCode);
        JsonElement warned = await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Huda, w.G1Science, w.GroupB), HttpStatusCode.Created);
        Assert.Equal("education.teaching.outside_specialization", warned.GetProperty("warnings")[0].GetString());

        // Art applies from term 3: assigned from then, and a class teacher for 1A.
        JsonElement art = await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Huda, g1Art, w.GroupB, start: w.T3), HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, Assignments,
            new { userId = w.Noura, academicYearId = w.Year, kind = "ClassTeacher", groupId = w.GroupA, role = "Lead" }, HttpStatusCode.Created);

        // Coverage of the current term: 2 grade subjects × 2 groups + 2 class-teacher slots; Science 1A and 1B's class
        // teacher are unassigned.
        JsonElement coverage = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}/coverage?academicYearId={w.Year}", null, HttpStatusCode.OK);
        Assert.Equal(w.T2, coverage.GetProperty("termId").GetGuid());
        Assert.Equal(6, coverage.GetProperty("rows").GetArrayLength());
        Assert.Equal(2, coverage.GetProperty("unassigned").GetInt32());
        JsonElement mathA = coverage.GetProperty("rows").EnumerateArray().Single(r =>
            r.GetProperty("gradeSubjectId").ValueKind != JsonValueKind.Null && r.GetProperty("gradeSubjectId").GetGuid() == w.G1Math
            && r.GetProperty("groupId").GetGuid() == w.GroupA);
        Assert.Equal(w.Noura, mathA.GetProperty("lead").GetProperty("userId").GetGuid());
        Assert.Equal(w.Fahad, mathA.GetProperty("coTeachers")[0].GetProperty("userId").GetGuid());

        // Ending Noura's Math from term 3 keeps term 2; ending Huda's Art in its first term removes it.
        Guid leadId = lead.GetProperty("id").GetGuid();
        JsonElement ended = await SendAsync(ahmed, HttpMethod.Post, $"{Assignments}/{leadId}/end", new { termId = w.T3 }, HttpStatusCode.OK);
        Assert.False(ended.GetProperty("removed").GetBoolean());
        JsonElement inT2 = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}?termId={w.T2}&userId={w.Noura}&kind=Subject", null, HttpStatusCode.OK);
        JsonElement inT3 = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}?termId={w.T3}&userId={w.Noura}&kind=Subject", null, HttpStatusCode.OK);
        Assert.Equal(1, inT2.GetArrayLength());
        Assert.Equal(0, inT3.GetArrayLength());
        Assert.True((await SendAsync(ahmed, HttpMethod.Post, $"{Assignments}/{art.GetProperty("assignment").GetProperty("id").GetGuid()}/end",
            new { termId = w.T3 }, HttpStatusCode.OK)).GetProperty("removed").GetBoolean());

        // Fahad can now lead 1A Math from term 3.
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupA, start: w.T3), HttpStatusCode.Created);

        // Removing Science from Grade 1 in term 3 ends Huda's Science there; the term is now in use.
        await SendAsync(ahmed, HttpMethod.Put, $"{Api}/grade-subjects/grades/{w.G1}?termId={w.T3}",
            new[] { new { subjectId = w.Science, requirement = (string?)null } }, HttpStatusCode.OK);
        JsonElement science = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}?subjectId={w.Science}", null, HttpStatusCode.OK);
        Assert.Equal(w.T3, science.EnumerateArray().Single().GetProperty("endTermId").GetGuid());

        // It cannot run into term 3 again. Its other values can still change.
        string scienceUrl = $"{Assignments}/{science[0].GetProperty("id").GetGuid()}";
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.teaching.not_in_term",
            ahmed.PutAsJsonAsync(TestApi.Url(scienceUrl), new { note = "Longer", endTermId = (Guid?)null }));
        await SendAsync(ahmed, HttpMethod.Put, scienceUrl, new { note = "Ended", endTermId = w.T3 }, HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/terms/{w.T3}"))).StatusCode);

        // A grade, subject or group with assignments cannot be deleted.
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/subjects/{w.Science}"))).StatusCode);
    }

    [Fact]
    public async Task OnlyMistakesAreRemoved_AndAClosedYearTakesNoChanges()
    {
        using HttpClient ahmed = await AhmedAsync();
        World w = await WorldAsync(ahmed);

        // An assignment that covered a past term is ended, not removed; one from the current term can be removed.
        Guid past = (await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Math, w.GroupA, start: w.T1), HttpStatusCode.Created))
            .GetProperty("assignment").GetProperty("id").GetGuid();
        HttpResponseMessage refused = await ahmed.DeleteAsync(TestApi.Url($"{Assignments}/{past}"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("education.teaching.started", await refused.CodeAsync());
        Guid mistake = (await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupB), HttpStatusCode.Created))
            .GetProperty("assignment").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"{Assignments}/{mistake}"))).StatusCode);

        // Update: role and note; the version guards concurrent edits.
        HttpResponseMessage updated = await ahmed.PutAsJsonAsync(TestApi.Url($"{Assignments}/{past}"), new { role = "CoTeacher", note = "نصف الحصص" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("CoTeacher", (await updated.ReadAsync<JsonElement>()).GetProperty("role").GetString());

        // A completed year refuses new assignments.
        await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{w.Year}/activate", null, HttpStatusCode.OK);
        await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{w.Year}/complete", null, HttpStatusCode.OK);
        Assert.Equal("education.teaching.year_closed", await RefusedAsync(ahmed, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupB)));
    }

    [Fact]
    public async Task RunningAssignments_CopyToTheNextYear_MatchingGroupsByCode()
    {
        using HttpClient ahmed = await AhmedAsync();
        World w = await WorldAsync(ahmed);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Math, w.GroupA), HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupB), HttpStatusCode.Created);

        Guid next = await CreateAsync(ahmed, $"{Api}/academic-years", new { nameAr = "العام القادم", nameEn = "Next year", startDate = D(210), endDate = D(500) });
        Guid first = (await SendAsync(ahmed, HttpMethod.Post, $"{Api}/academic-years/{next}/terms",
            new { nameAr = "T1", nameEn = "T1", startDate = D(210), endDate = D(350) }, HttpStatusCode.OK)).GetProperty("id").GetGuid();
        await CreateAsync(ahmed, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = next, code = "1A", nameAr = "الأول أ", nameEn = "1A", gradeId = w.G1 });

        JsonElement copied = await SendAsync(ahmed, HttpMethod.Post, $"{Assignments}/copy",
            new { fromAcademicYearId = w.Year, toAcademicYearId = next }, HttpStatusCode.OK);
        Assert.Equal(1, copied.GetProperty("created").GetInt32());
        Assert.Equal("education.teaching.group_invalid", copied.GetProperty("skipped")[0].GetProperty("reason").GetString());
        JsonElement inNext = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}?academicYearId={next}", null, HttpStatusCode.OK);
        Assert.Equal(first, inNext.EnumerateArray().Single().GetProperty("startTermId").GetGuid());
        Assert.Equal(w.Noura, inNext[0].GetProperty("userId").GetGuid());

        // Copying again creates nothing new: the slot is taken.
        JsonElement again = await SendAsync(ahmed, HttpMethod.Post, $"{Assignments}/copy",
            new { fromAcademicYearId = w.Year, toAcademicYearId = next }, HttpStatusCode.OK);
        Assert.Equal(0, again.GetProperty("created").GetInt32());
    }

    [Fact]
    public async Task ATeacherWithOnlyTheirOwnView_CannotReadTheBranchAssignments()
    {
        using HttpClient sara = await SaraAsync();
        sara.WorkIn(Jeddah);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.GetAsync(TestApi.Url($"{Api}/branches/{Jeddah}/assignments"))).StatusCode);
        sara.WorkIn(Riyadh);
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/assignments"))).StatusCode);
    }

    [Fact]
    public async Task ATeacherSeesOnlyTheirOwnTeaching()
    {
        using HttpClient ahmed = await AhmedAsync();
        World w = await WorldAsync(ahmed);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Math, w.GroupA), HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupB), HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Science, w.GroupB, start: w.T3), HttpStatusCode.Created);

        using (HttpClient first = await Factory.SignInAsync("noura@demo.masara.local", w.NouraPassword))
        {
            Assert.True((await first.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/change-password"),
                new { currentPassword = w.NouraPassword, newPassword = NewPassword })).IsSuccessStatusCode);
        }

        using HttpClient noura = await Factory.SignInAsync("noura@demo.masara.local", NewPassword, Riyadh);
        JsonElement mine = await SendAsync(noura, HttpMethod.Get, $"{Api}/me/teaching?branchId={Riyadh}&academicYearId={w.Year}", null, HttpStatusCode.OK);
        Assert.Equal(w.T2, mine.GetProperty("termId").GetGuid());
        JsonElement only = mine.GetProperty("assignments").EnumerateArray().Single();
        Assert.Equal(w.GroupA, only.GetProperty("groupId").GetGuid());
        Assert.Equal(2, mine.GetProperty("subjects").GetArrayLength());
        JsonElement next = await SendAsync(noura, HttpMethod.Get, $"{Api}/me/teaching?branchId={Riyadh}&academicYearId={w.Year}&termId={w.T3}", null, HttpStatusCode.OK);
        Assert.Equal(2, next.GetProperty("assignments").GetArrayLength());

        // The branch-wide list, coverage and teachers list are not hers to read; another branch is not found.
        Assert.Equal(HttpStatusCode.Forbidden, (await noura.GetAsync(TestApi.Url(Assignments))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noura.GetAsync(TestApi.Url($"{Assignments}/coverage"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noura.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/teachers"))).StatusCode);
        HttpResponseMessage jeddah = await noura.GetAsync(TestApi.Url($"{Api}/me/teaching?branchId={Jeddah}"));
        Assert.True(jeddah.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, $"{(int)jeddah.StatusCode}");

        // Every start is in the outbox for later scoring.
        Assert.Equal(3L, await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%TeachingAssignmentStarted%'"));
        Assert.True(await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%TeacherSpecializationsChanged%'") >= 3);
    }

    [Fact]
    public async Task DeactivatingATeacher_EndsTheirRunningAssignmentsFromTheCurrentTerm()
    {
        using HttpClient ahmed = await AhmedAsync();
        World w = await WorldAsync(ahmed);
        Guid running = (await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Math, w.GroupA, start: w.T1), HttpStatusCode.Created))
            .GetProperty("assignment").GetProperty("id").GetGuid();
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Noura, w.G1Science, w.GroupA, start: w.T3), HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, Assignments, Subject(w, w.Fahad, w.G1Math, w.GroupB), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{w.Noura}/deactivate"), null)).StatusCode);
        await Factory.ProcessOutboxAsync();

        JsonElement hers = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}?userId={w.Noura}", null, HttpStatusCode.OK);
        JsonElement kept = hers.EnumerateArray().Single();
        Assert.Equal(running, kept.GetProperty("id").GetGuid());
        Assert.Equal(w.T2, kept.GetProperty("endTermId").GetGuid());
        Assert.Equal(1, (await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}?userId={w.Fahad}", null, HttpStatusCode.OK)).GetArrayLength());

        // Her slot shows as unassigned in the current term.
        JsonElement coverage = await SendAsync(ahmed, HttpMethod.Get, $"{Assignments}/coverage?academicYearId={w.Year}", null, HttpStatusCode.OK);
        JsonElement mathA = coverage.GetProperty("rows").EnumerateArray().Single(r =>
            r.GetProperty("gradeSubjectId").ValueKind != JsonValueKind.Null && r.GetProperty("gradeSubjectId").GetGuid() == w.G1Math
            && r.GetProperty("groupId").GetGuid() == w.GroupA);
        Assert.Equal(JsonValueKind.Null, mathA.GetProperty("lead").ValueKind);
    }
}
