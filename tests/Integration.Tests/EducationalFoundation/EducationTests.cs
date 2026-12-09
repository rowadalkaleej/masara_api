using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Educational Management: v2:AC-001…007, 025, 027 and FR-EDU-*.</summary>
public sealed class EducationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";
    private static readonly string[] Wheelchair = ["WheelchairAccess"];
    private static readonly string[] StructureEditor = ["education.structure.view", "education.structure.manage"];

    private static async Task<JsonElement> PostAsync(HttpClient client, string url, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<Guid> ActiveYearAsync(HttpClient ahmed, string name, string start, string end)
    {
        Guid year = Id(await PostAsync(ahmed, $"{Api}/academic-years", new { nameAr = name, nameEn = name, startDate = start, endDate = end }));
        await PostAsync(ahmed, $"{Api}/academic-years/{year}/activate", new { }, HttpStatusCode.OK);
        return year;
    }

    [Fact]
    public async Task AcademicCalendar_TermsDoNotOverlap_AndOneYearIsActive()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid year = await ActiveYearAsync(ahmed, "2026/2027", "2026-08-30", "2027-06-20");
        await PostAsync(ahmed, $"{Api}/academic-years/{year}/terms", new { nameAr = "الفصل الأول", nameEn = "Term 1", startDate = "2026-08-30", endDate = "2027-01-10" }, HttpStatusCode.OK);
        HttpResponseMessage overlap = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/academic-years/{year}/terms"),
            new { nameAr = "الفصل الثاني", nameEn = "Term 2", startDate = "2027-01-05", endDate = "2027-06-20" });
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("education.terms.overlap", await overlap.CodeAsync());
        await PostAsync(ahmed, $"{Api}/academic-years/{year}/terms", new { nameAr = "الصيفي", nameEn = "Summer", kind = "Supplementary", startDate = "2027-01-05", endDate = "2027-02-01" }, HttpStatusCode.OK);
        HttpResponseMessage outside = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/academic-years/{year}/terms"),
            new { nameAr = "خارج", nameEn = "Outside", startDate = "2027-06-01", endDate = "2027-07-01" });
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);

        // One calendar: terms have no branch, and a branch cannot start or close a year of its own.
        Assert.Equal(0L, await Factory.ScalarAsync<long>(
            "select count(*) from information_schema.columns where table_schema = 'education' and table_name = 'academic_terms' and column_name = 'BranchId'"));
        using HttpClient sara = await SaraAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PostAsync(TestApi.Url($"{Api}/branches/{Riyadh}/academic-years/{year}/start"), null)).StatusCode);
        JsonElement read = await (await sara.GetAsync(TestApi.Url($"{Api}/academic-years/{year}"))).ReadAsync<JsonElement>();
        Assert.Equal(2, read.GetProperty("terms").GetArrayLength());

        // R4: at most one Active year; starting the next means completing the current one first.
        Guid next = Id(await PostAsync(ahmed, $"{Api}/academic-years", new { nameAr = "2027/2028", nameEn = "2027/2028", startDate = "2027-08-29", endDate = "2028-06-18" }));
        HttpResponseMessage second = await ahmed.PostAsync(TestApi.Url($"{Api}/academic-years/{next}/activate"), null);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("education.academic_years.active_exists", await second.CodeAsync());
        await PostAsync(ahmed, $"{Api}/academic-years/{year}/complete", new { }, HttpStatusCode.OK);
        await PostAsync(ahmed, $"{Api}/academic-years/{next}/activate", new { }, HttpStatusCode.OK);
        Assert.Equal(1L, await Factory.ScalarAsync<long>("select count(*) from education.academic_years where \"Status\" = 1"));

        // Reopening the completed year is activating it again, which waits for the active one to close.
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.PostAsync(TestApi.Url($"{Api}/academic-years/{year}/activate"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsync(TestApi.Url($"{Api}/academic-years/{next}/complete"), null)).StatusCode);
    }

    [Fact]
    public async Task StructureIsGlobal_AndGroupsAreThePerBranchPart()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid stage = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "EARLY", nameAr = "الطفولة المبكرة", nameEn = "Early childhood", attributes = new { ageMinMonths = 36, ageMaxMonths = 72 } }));
        Guid noGrades = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "VOC", nameAr = "التأهيل", nameEn = "Vocational" }));
        Guid grade = Id(await PostAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage }));
        Guid subject = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" }));
        Guid program = Id(await PostAsync(ahmed, $"{Api}/programs", new { code = "EIP", nameAr = "التدخل المبكر", nameEn = "Early intervention" }));
        Assert.NotEqual(Guid.Empty, noGrades);

        // Facility types and group types were removed from the application (2026-12-03); branch offerings too (2026-12-09).
        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.GetAsync(TestApi.Url($"{Api}/facility-types"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.GetAsync(TestApi.Url($"{Api}/group-types"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ahmed.GetAsync(TestApi.Url($"{Api}/offerings/matrix?kind=Program"))).StatusCode);

        HttpResponseMessage gs = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/grade-subjects/grades/{grade}"), new[] { new { subjectId = subject, requirement = "Mandatory" } });
        Assert.Equal(HttpStatusCode.OK, gs.StatusCode);

        // A definition made once is seen in every branch.
        using HttpClient sara = await SaraAsync();
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Dammam);
        foreach (HttpClient reader in new[] { sara, mohamed })
        {
            JsonElement subjects = await (await reader.GetAsync(TestApi.Url($"{Api}/subjects"))).ReadAsync<JsonElement>();
            Assert.Contains(subject, subjects.GetProperty("items").EnumerateArray().Select(Id));
        }

        Guid year = await ActiveYearAsync(ahmed, "2026/2027", "2026-08-30", "2027-06-20");
        Guid room = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/facilities", new { code = "R-101", nameAr = "قاعة ١٠١", nameEn = "Room 101", capacity = 6, accessibilityFeatures = Wheelchair }));
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Jeddah}/facilities"),
            new { code = "J-1", nameAr = "ج", nameEn = "J", capacity = 4 })).StatusCode);

        // A group with no grade, stage or program is valid (AC-007); any grade or program can be used in any branch.
        JsonElement group = await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new
        {
            academicYearId = year, code = "SUN", nameAr = "مجموعة الشمس", nameEn = "Sun group", defaultFacilityId = room,
        });
        Assert.Equal(8, group.GetProperty("capacity").GetInt32());
        Assert.Contains("education.groups.facility_capacity_below", group.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "MOON", nameAr = "القمر", nameEn = "Moon", gradeId = grade });
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "STAR", nameAr = "النجوم", nameEn = "Stars", programId = program });

        // Used definitions cannot be deleted; a completed year takes no new groups.
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/programs/{program}"))).StatusCode);
        await PostAsync(ahmed, $"{Api}/academic-years/{year}/complete", new { }, HttpStatusCode.OK);
        HttpResponseMessage closed = await sara.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/groups"),
            new { academicYearId = year, code = "LATE", nameAr = "متأخر", nameEn = "Late" });
        Assert.Equal("education.groups.year_closed", await closed.CodeAsync());
    }

    [Fact]
    public async Task EditingTheStructure_NeedsStructureManage_WhichCanBeGranted()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();

        // Sara, a branch manager, reads subjects but may not change them.
        HttpResponseMessage refused = await sara.PostAsJsonAsync(TestApi.Url($"{Api}/subjects"), new { code = "ART", nameAr = "الفنون", nameEn = "Art" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        // Granted through a platform role, she can; codes stay unique across the whole system.
        string editor = (await PostAsync(ahmed, "/api/v1/identity/roles",
            new { nameAr = "محرر الهيكل", nameEn = "Structure editor", level = "platform", permissions = StructureEditor }))
            .GetProperty("id").GetString()!;
        Guid saraId = await Factory.UserIdAsync(ApiFactory.Sara);
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, saraId, Guid.Parse(editor), null)).StatusCode);

        using HttpClient granted = await SaraAsync();
        await PostAsync(granted, $"{Api}/subjects", new { code = "ART", nameAr = "الفنون", nameEn = "Art" });
        HttpResponseMessage duplicate = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/subjects"), new { code = "ART", nameAr = "فن", nameEn = "Arts" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task CopyingGroups_SkipsWhatANewGroupCouldNotBe_AndDropsAnInactiveFacility()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid program = Id(await PostAsync(ahmed, $"{Api}/programs", new { code = "EIP", nameAr = "التدخل المبكر", nameEn = "Early intervention" }));
        Guid year = await ActiveYearAsync(ahmed, "2026/2027", "2026-08-30", "2027-06-20");
        Guid next = Id(await PostAsync(ahmed, $"{Api}/academic-years", new { nameAr = "2027/2028", nameEn = "2027/2028", startDate = "2027-08-29", endDate = "2028-06-18" }));

        using HttpClient sara = await SaraAsync();
        Guid room = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/facilities", new { code = "R-1", nameAr = "قاعة", nameEn = "Room", capacity = 10 }));

        Guid withProgram = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "A1", nameAr = "أ", nameEn = "Alpha", programId = program }));
        Guid withRoom = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "B1", nameAr = "ب", nameEn = "Beta", defaultFacilityId = room }));
        Guid sameName = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "C1", nameAr = "ج", nameEn = "Gamma" }));
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = next, code = "X1", nameAr = "س", nameEn = "Gamma" });
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/facilities/{room}/status", new { status = "Inactive" }, HttpStatusCode.OK);
        // The program is retired before the copy.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.PostAsync(TestApi.Url($"{Api}/programs/{program}/deactivate"), null)).StatusCode);

        JsonElement copied = await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups/copy",
            new { targetAcademicYearId = next, groupIds = new[] { withProgram, withRoom, sameName } }, HttpStatusCode.OK);

        Assert.Equal(["A1", "C1"], copied.GetProperty("skippedCodes").EnumerateArray().Select(c => c.GetString()));
        Guid copy = Assert.Single(copied.GetProperty("created").EnumerateArray().Select(c => c.GetGuid()));
        JsonElement beta = await (await sara.GetAsync(TestApi.Url($"{Api}/branches/{Riyadh}/groups/{copy}"))).ReadAsync<JsonElement>();
        Assert.Equal("B1", beta.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, beta.GetProperty("defaultFacilityId").ValueKind);
    }

    [Fact]
    public async Task BranchServices_AreSelectedPerBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement assessment = await CatalogDefinitionTests.CreateAsync(ahmed, "assessment-types",
            new { code = "OBS", nameAr = "الملاحظة", nameEn = "Observation", attributes = new { nature = "Educational", purpose = new { en = "Baseline" } } });
        using HttpClient sara = await SaraAsync();
        HttpResponseMessage set = await sara.PutAsJsonAsync(TestApi.Url($"/api/v1/catalog/branches/{Riyadh}/services"),
            new { kind = "AssessmentType", definitionId = CatalogDefinitionTests.Id(assessment), status = "TemporarilyUnavailable", unavailableUntil = "2027-01-01" });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        JsonElement list = await (await sara.GetAsync(TestApi.Url($"/api/v1/catalog/branches/{Riyadh}/services"))).ReadAsync<JsonElement>();
        Assert.Equal("TemporarilyUnavailable", list[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PutAsJsonAsync(TestApi.Url($"/api/v1/catalog/branches/{Dammam}/services"),
            new { kind = "AssessmentType", definitionId = CatalogDefinitionTests.Id(assessment) })).StatusCode);
    }
}
