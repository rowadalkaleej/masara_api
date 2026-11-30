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
    public async Task AcademicCalendar_TermsDoNotOverlap_AndABranchHasOneCurrentYear()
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

        using HttpClient sara = await SaraAsync();
        JsonElement calendar = await PostAsync(sara, $"{Api}/branches/{Riyadh}/academic-years/{year}/start", new { }, HttpStatusCode.OK);
        Assert.Equal("Current", calendar.GetProperty("years")[0].GetProperty("branchStatus").GetString());
        Assert.Equal(2, calendar.GetProperty("years")[0].GetProperty("terms").GetArrayLength());

        Guid next = await ActiveYearAsync(ahmed, "2027/2028", "2027-08-29", "2028-06-18");
        HttpResponseMessage second = await sara.PostAsync(TestApi.Url($"{Api}/branches/{Riyadh}/academic-years/{next}/start"), null);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("education.calendar.current_exists", await second.CodeAsync());
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/academic-years/{next}/start?closeCurrent=true", new { }, HttpStatusCode.OK);
        Assert.Equal(1L, await Factory.ScalarAsync<long>("select count(*) from education.branch_academic_years where \"Status\" = 1"));

        // Completing a year a branch still runs is refused; Sara cannot reach Jeddah's calendar as its manager.
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.PostAsync(TestApi.Url($"{Api}/academic-years/{next}/complete"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PostAsync(TestApi.Url($"{Api}/branches/{Jeddah}/academic-years/{next}/start"), null)).StatusCode);
    }

    [Fact]
    public async Task StructureOfferingsAndGroups_FollowTheBranchSelection()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid stage = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "EARLY", nameAr = "الطفولة المبكرة", nameEn = "Early childhood", attributes = new { ageMinMonths = 36, ageMaxMonths = 72 } }));
        Guid noGrades = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "VOC", nameAr = "التأهيل", nameEn = "Vocational" }));
        Guid grade = Id(await PostAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage }));
        Guid subject = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" }));
        Guid program = Id(await PostAsync(ahmed, $"{Api}/programs", new { code = "EIP", nameAr = "التدخل المبكر", nameEn = "Early intervention" }));
        Guid primary = Id(await PostAsync(ahmed, $"{Api}/group-types", new { code = "PRIMARY", nameAr = "مجموعة أساسية", nameEn = "Primary group", attributes = new { isPrimary = true } }));
        Guid classroom = Id(await PostAsync(ahmed, $"{Api}/facility-types", new { code = "CLASS", nameAr = "فصل", nameEn = "Classroom" }));
        Assert.NotEqual(Guid.Empty, noGrades);

        HttpResponseMessage gs = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/grade-subjects/grades/{grade}"), new[] { new { subjectId = subject, requirement = "Mandatory" } });
        Assert.Equal(HttpStatusCode.OK, gs.StatusCode);

        Guid year = await ActiveYearAsync(ahmed, "2026/2027", "2026-08-30", "2027-06-20");
        using HttpClient sara = await SaraAsync();
        HttpResponseMessage offered = await sara.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/offerings"), new { kind = "Program", definitionId = program });
        Assert.Equal(HttpStatusCode.OK, offered.StatusCode);
        JsonElement matrix = await (await ahmed.GetAsync(TestApi.Url($"{Api}/offerings/matrix?kind=Program"))).ReadAsync<JsonElement>();
        Assert.Single(matrix.GetProperty("cells").EnumerateArray());

        Guid room = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/facilities", new { code = "R-101", nameAr = "قاعة ١٠١", nameEn = "Room 101", facilityTypeId = classroom, capacity = 6, accessibilityFeatures = Wheelchair }));
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Jeddah}/facilities"),
            new { code = "J-1", nameAr = "ج", nameEn = "J", facilityTypeId = classroom, capacity = 4 })).StatusCode);

        // A group with no grade, stage or program is valid (AC-007); a program the branch does not offer is not (D6).
        JsonElement group = await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new
        {
            academicYearId = year, code = "SUN", nameAr = "مجموعة الشمس", nameEn = "Sun group", groupTypeId = primary, defaultFacilityId = room,
        });
        Assert.Equal(8, group.GetProperty("capacity").GetInt32());
        Assert.Contains("education.groups.facility_capacity_below", group.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        HttpResponseMessage notOffered = await sara.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/groups"),
            new { academicYearId = year, code = "MOON", nameAr = "القمر", nameEn = "Moon", groupTypeId = primary, gradeId = grade });
        Assert.Equal(HttpStatusCode.BadRequest, notOffered.StatusCode);
        Assert.Equal("education.groups.not_offered", await notOffered.CodeAsync());
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "STAR", nameAr = "النجوم", nameEn = "Stars", groupTypeId = primary, programId = program });

        // Used definitions cannot be deleted; a closed branch year takes no new groups.
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/programs/{program}"))).StatusCode);
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/academic-years/{year}/start", new { }, HttpStatusCode.OK);
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/academic-years/{year}/close", new { }, HttpStatusCode.OK);
        HttpResponseMessage closed = await sara.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/groups"),
            new { academicYearId = year, code = "LATE", nameAr = "متأخر", nameEn = "Late", groupTypeId = primary });
        Assert.Equal("education.groups.year_closed", await closed.CodeAsync());
    }

    [Fact]
    public async Task CopyingGroups_SkipsWhatANewGroupCouldNotBe_AndDropsAnInactiveFacility()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid program = Id(await PostAsync(ahmed, $"{Api}/programs", new { code = "EIP", nameAr = "التدخل المبكر", nameEn = "Early intervention" }));
        Guid primary = Id(await PostAsync(ahmed, $"{Api}/group-types", new { code = "PRIMARY", nameAr = "مجموعة أساسية", nameEn = "Primary group" }));
        Guid classroom = Id(await PostAsync(ahmed, $"{Api}/facility-types", new { code = "CLASS", nameAr = "فصل", nameEn = "Classroom" }));
        Guid year = await ActiveYearAsync(ahmed, "2026/2027", "2026-08-30", "2027-06-20");
        Guid next = await ActiveYearAsync(ahmed, "2027/2028", "2027-08-29", "2028-06-18");

        using HttpClient sara = await SaraAsync();
        // The program is offered in Riyadh for the first year only.
        HttpResponseMessage offered = await sara.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/offerings"),
            new { kind = "Program", definitionId = program, academicYearId = year });
        Assert.Equal(HttpStatusCode.OK, offered.StatusCode);
        Guid room = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/facilities", new { code = "R-1", nameAr = "قاعة", nameEn = "Room", facilityTypeId = classroom, capacity = 10 }));

        Guid withProgram = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "A1", nameAr = "أ", nameEn = "Alpha", groupTypeId = primary, programId = program }));
        Guid withRoom = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "B1", nameAr = "ب", nameEn = "Beta", groupTypeId = primary, defaultFacilityId = room }));
        Guid sameName = Id(await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = year, code = "C1", nameAr = "ج", nameEn = "Gamma", groupTypeId = primary }));
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/groups", new { academicYearId = next, code = "X1", nameAr = "س", nameEn = "Gamma", groupTypeId = primary });
        await PostAsync(sara, $"{Api}/branches/{Riyadh}/facilities/{room}/status", new { status = "Inactive" }, HttpStatusCode.OK);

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
