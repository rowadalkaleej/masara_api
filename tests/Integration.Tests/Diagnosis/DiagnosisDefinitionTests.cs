using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Diagnosis;

/// <summary>Diagnosis v2 step 1: the category tree (C1–C4), diagnoses with their classifications (D2, D5, O6) and the
/// links Education keeps to them (O2, O3).</summary>
public sealed class DiagnosisDefinitionTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/diagnosis";
    private const string Edu = "/api/v1/education";

    private static Task<JsonElement> Send(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected) =>
        SchoolWorld.SendAsync(client, method, url, body, expected);

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<Guid> CategoryAsync(HttpClient c, string code, Guid? parentId = null) =>
        Id(await Send(c, HttpMethod.Post, $"{Api}/categories", new { code, nameAr = $"فئة {code}", nameEn = $"Category {code}", parentId }, HttpStatusCode.Created));

    private static object Icd(string standardCode, Guid? id = null) =>
        new { id, system = "ICD10", standardCode, version = "2019", officialName = $"Official {standardCode}", referenceUrl = "https://icd.who.int/browse10" };

    private static object DiagnosisBody(string code, Guid categoryId, params object[] classifications) => new
    {
        code, categoryId, nameAr = $"تشخيص {code}", nameEn = $"Diagnosis {code}", abbreviation = code, nature = "Clinical", classifications,
    };

    private static async Task<Guid> ActiveDiagnosisAsync(HttpClient c, string code, Guid categoryId)
    {
        Guid id = Id(await Send(c, HttpMethod.Post, $"{Api}/diagnoses", DiagnosisBody(code, categoryId), HttpStatusCode.Created));
        await Send(c, HttpMethod.Post, $"{Api}/diagnoses/{id}/activate", null, HttpStatusCode.OK);
        return id;
    }

    private static string[] Kinds(JsonElement problem) =>
        [.. problem.GetProperty("usage").EnumerateArray().Select(u => u.GetProperty("kind").GetString()!)];

    [Fact]
    public async Task Categories_FormATreeOfThreeLevels_AndAFourthIsRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid top = await CategoryAsync(ahmed, "DEV");
        Guid mid = await CategoryAsync(ahmed, "NDD", top);
        Guid leaf = await CategoryAsync(ahmed, "AUT", mid);

        JsonElement problem = await Send(ahmed, HttpMethod.Post, $"{Api}/categories",
            new { code = "DEEP", nameAr = "عميق", nameEn = "Deep", parentId = leaf }, HttpStatusCode.BadRequest);
        Assert.Equal("diagnosis.categories.too_deep", problem.GetProperty("code").GetString());

        // The same code again, or the same name under the same parent, is refused.
        Assert.Equal("diagnosis.categories.code_taken", (await Send(ahmed, HttpMethod.Post, $"{Api}/categories",
            new { code = "DEV", nameAr = "أخرى", nameEn = "Other" }, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        Assert.Equal("diagnosis.categories.name_taken", (await Send(ahmed, HttpMethod.Post, $"{Api}/categories",
            new { code = "DEV2", nameAr = "فئة DEV", nameEn = "Another" }, HttpStatusCode.Conflict)).GetProperty("code").GetString());

        JsonElement tree = await Send(ahmed, HttpMethod.Get, $"{Api}/categories/tree", null, HttpStatusCode.OK);
        JsonElement root = tree.EnumerateArray().Single();
        Assert.Equal("DEV", root.GetProperty("code").GetString());
        Assert.Equal(3, root.GetProperty("children")[0].GetProperty("children")[0].GetProperty("level").GetInt32());

        // A move under its own descendant is a cycle; a move that would make a fourth level is too deep.
        Assert.Equal("diagnosis.categories.move_cycle", (await Send(ahmed, HttpMethod.Post, $"{Api}/categories/{top}/move",
            new { parentId = leaf }, HttpStatusCode.BadRequest)).GetProperty("code").GetString());
        Guid other = await CategoryAsync(ahmed, "SEN");
        Guid otherChild = await CategoryAsync(ahmed, "VIS", other);
        Assert.Equal("diagnosis.categories.too_deep", (await Send(ahmed, HttpMethod.Post, $"{Api}/categories/{mid}/move",
            new { parentId = otherChild }, HttpStatusCode.BadRequest)).GetProperty("code").GetString());

        // Moving the middle level to the top lifts its child to level 2.
        JsonElement moved = await Send(ahmed, HttpMethod.Post, $"{Api}/categories/{mid}/move", new { parentId = (Guid?)null }, HttpStatusCode.OK);
        Assert.Equal(1, moved.GetProperty("level").GetInt32());
        Assert.Equal(2, (await Send(ahmed, HttpMethod.Get, $"{Api}/categories/{leaf}", null, HttpStatusCode.OK)).GetProperty("level").GetInt32());
    }

    [Fact]
    public async Task ACategory_IsDeletedOnlyWhenEmpty_AndTheRefusalListsWhatIsInIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid top = await CategoryAsync(ahmed, "DEV");
        Guid child = await CategoryAsync(ahmed, "NDD", top);
        Guid dx = Id(await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses", DiagnosisBody("AUT", child), HttpStatusCode.Created));

        JsonElement problem = await Send(ahmed, HttpMethod.Delete, $"{Api}/categories/{top}", null, HttpStatusCode.Conflict);
        Assert.Equal("diagnosis.categories.in_use", problem.GetProperty("code").GetString());
        Assert.Equal(["diagnosis.subcategories"], Kinds(problem));
        Assert.Equal(["diagnosis.diagnoses"], Kinds(await Send(ahmed, HttpMethod.Delete, $"{Api}/categories/{child}", null, HttpStatusCode.Conflict)));

        await Send(ahmed, HttpMethod.Delete, $"{Api}/diagnoses/{dx}", null, HttpStatusCode.NoContent);
        await Send(ahmed, HttpMethod.Delete, $"{Api}/categories/{child}", null, HttpStatusCode.NoContent);
        await Send(ahmed, HttpMethod.Delete, $"{Api}/categories/{top}", null, HttpStatusCode.NoContent);
        Assert.Empty((await Send(ahmed, HttpMethod.Get, $"{Api}/categories/tree", null, HttpStatusCode.OK)).EnumerateArray());
    }

    [Fact]
    public async Task ADiagnosis_StartsAsDraft_GetsGeneratedClassificationCodes_AndIsActivatedByTheSupervisorRole()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid cat = await CategoryAsync(ahmed, "NDD");

        JsonElement created = await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses",
            DiagnosisBody("AUT", cat, Icd("F84.0"), new { system = "DSM5TR", standardCode = "299.00", officialName = "Autism spectrum disorder" }),
            HttpStatusCode.Created);
        Guid id = Id(created);
        Assert.Equal("Draft", created.GetProperty("status").GetString());
        JsonElement[] cls = [.. created.GetProperty("classifications").EnumerateArray()];
        Assert.Equal(2, cls.Length);
        Assert.All(cls, c => Assert.Matches("^CLS-[0-9]{6}$", c.GetProperty("code").GetString()));
        Assert.Equal("NDD", created.GetProperty("categoryPath")[0].GetProperty("code").GetString());

        // A Draft diagnosis is not offered in pickers.
        Assert.Empty((await Send(ahmed, HttpMethod.Get, $"{Api}/diagnoses/lookup", null, HttpStatusCode.OK)).EnumerateArray());

        // Updating keeps a classification sent back with its id (and its code) and replaces the rest.
        Guid keptId = Id(cls[0]);
        string keptCode = cls[0].GetProperty("code").GetString()!;
        JsonElement updated = await Send(ahmed, HttpMethod.Put, $"{Api}/diagnoses/{id}",
            DiagnosisBody("AUT", cat, Icd("F84.0", keptId), Icd("F84.1")), HttpStatusCode.OK);
        JsonElement[] after = [.. updated.GetProperty("classifications").EnumerateArray()];
        Assert.Equal(2, after.Length);
        Assert.Equal(keptCode, after.Single(c => Id(c) == keptId).GetProperty("code").GetString());
        Assert.DoesNotContain(after, c => c.GetProperty("standardCode").GetString() == "299.00");

        // The same system and standard code twice, and a reference that is not https, are refused.
        await Send(ahmed, HttpMethod.Put, $"{Api}/diagnoses/{id}", DiagnosisBody("AUT", cat, Icd("F84.0"), Icd("F84.0")), HttpStatusCode.Conflict);
        await Send(ahmed, HttpMethod.Put, $"{Api}/diagnoses/{id}", DiagnosisBody("AUT", cat,
            new { system = "ICD10", standardCode = "F84.0", officialName = "x", referenceUrl = "http://insecure.example" }), HttpStatusCode.BadRequest);
        await Send(ahmed, HttpMethod.Put, $"{Api}/diagnoses/{id}", DiagnosisBody("AUT", cat,
            new { system = "Other", standardCode = "X1", officialName = "x" }), HttpStatusCode.BadRequest);

        // Activated, it shows in the lookup; deactivated, it leaves it again.
        JsonElement active = await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses/{id}/activate", null, HttpStatusCode.OK);
        Assert.Equal("Active", active.GetProperty("status").GetString());
        Assert.Single((await Send(ahmed, HttpMethod.Get, $"{Api}/diagnoses/lookup?search=aut", null, HttpStatusCode.OK)).EnumerateArray());
        await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses/{id}/deactivate", null, HttpStatusCode.OK);
        Assert.Empty((await Send(ahmed, HttpMethod.Get, $"{Api}/diagnoses/lookup", null, HttpStatusCode.OK)).EnumerateArray());

        // The list filters by status and by a category including its sub-categories.
        JsonElement page = await Send(ahmed, HttpMethod.Get, $"{Api}/diagnoses?status=Inactive&categoryId={cat}", null, HttpStatusCode.OK);
        Assert.Equal("AUT", page.GetProperty("items").EnumerateArray().Single().GetProperty("code").GetString());
    }

    [Fact]
    public async Task ADiagnosis_InAnInactiveCategory_CannotBeActivated()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid top = await CategoryAsync(ahmed, "DEV");
        Guid child = await CategoryAsync(ahmed, "NDD", top);
        Guid dx = Id(await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses", DiagnosisBody("AUT", child), HttpStatusCode.Created));

        await Send(ahmed, HttpMethod.Post, $"{Api}/categories/{top}/status", new { active = false }, HttpStatusCode.OK);

        // The pickers' lookups leave out the inactive branch but still resolve a chosen id.
        Assert.Empty((await Send(ahmed, HttpMethod.Get, $"{Api}/categories/lookup", null, HttpStatusCode.OK)).EnumerateArray());
        JsonElement byIds = await Send(ahmed, HttpMethod.Get, $"{Api}/categories/lookup?ids={top},{child}", null, HttpStatusCode.OK);
        Assert.Equal(2, byIds.GetArrayLength());
        Assert.All(byIds.EnumerateArray(), c => Assert.False(c.GetProperty("isEffectivelyActive").GetBoolean()));

        Assert.Equal("diagnosis.diagnoses.category_inactive", (await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses/{dx}/activate", null,
            HttpStatusCode.BadRequest)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AStaleIfMatch_IsAConflict()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid cat = await CategoryAsync(ahmed, "NDD");

        HttpResponseMessage read = await ahmed.GetAsync(TestApi.Url($"{Api}/categories/{cat}"));
        string etag = read.Headers.ETag!.Tag;
        using HttpRequestMessage first = new(HttpMethod.Put, TestApi.Url($"{Api}/categories/{cat}"))
        {
            Content = JsonContent.Create(new { nameAr = "اسم", nameEn = "Name" }),
        };
        first.Headers.TryAddWithoutValidation("If-Match", etag);
        Assert.Equal(HttpStatusCode.OK, (await ahmed.SendAsync(first)).StatusCode);

        using HttpRequestMessage stale = new(HttpMethod.Put, TestApi.Url($"{Api}/categories/{cat}"))
        {
            Content = JsonContent.Create(new { nameAr = "اسم آخر", nameEn = "Other name" }),
        };
        stale.Headers.TryAddWithoutValidation("If-Match", etag);
        HttpResponseMessage response = await ahmed.SendAsync(stale);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Staff_ReadTheDefinitions_ButOnlyTheSupervisorRoleEditsThem()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid cat = await CategoryAsync(ahmed, "NDD");
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);

        await Send(noura, HttpMethod.Get, $"{Api}/categories/tree", null, HttpStatusCode.OK);
        await Send(noura, HttpMethod.Get, $"{Api}/diagnoses", null, HttpStatusCode.OK);
        await Send(noura, HttpMethod.Post, $"{Api}/categories", new { code = "X", nameAr = "س", nameEn = "X" }, HttpStatusCode.Forbidden);
        await Send(noura, HttpMethod.Post, $"{Api}/diagnoses", DiagnosisBody("AUT", cat), HttpStatusCode.Forbidden);
        await Send(noura, HttpMethod.Delete, $"{Api}/categories/{cat}", null, HttpStatusCode.Forbidden);

        using HttpClient anonymous = Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url($"{Api}/categories/tree"))).StatusCode);
    }

    [Fact]
    public async Task Teachers_AreLinkedToActiveDiagnoses_AndTheLinkBlocksDeletingTheDiagnosis()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid cat = await CategoryAsync(ahmed, "NDD");
        Guid autism = await ActiveDiagnosisAsync(ahmed, "AUT", cat);
        Guid draft = Id(await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses", DiagnosisBody("ADHD", cat), HttpStatusCode.Created));
        string url = $"{Edu}/branches/{Riyadh}/teachers/{w.Noura}/specialization";
        object Spec(params Guid[] diagnosisIds) => new { subjectIds = new[] { w.Math }, gradeIds = new[] { w.G1 }, diagnosisIds };

        // A Draft diagnosis cannot be picked.
        JsonElement problem = await Send(ahmed, HttpMethod.Put, url, Spec(draft), HttpStatusCode.Conflict);
        Assert.Equal("education.teachers.diagnosis_invalid", problem.GetProperty("code").GetString());

        JsonElement teacher = await Send(ahmed, HttpMethod.Put, url, Spec(autism), HttpStatusCode.OK);
        Assert.Equal("AUT", teacher.GetProperty("diagnoses").EnumerateArray().Single().GetProperty("code").GetString());

        // The list filters by diagnosis.
        JsonElement list = await Send(ahmed, HttpMethod.Get, $"{Edu}/branches/{Riyadh}/teachers?diagnosisId={autism}", null, HttpStatusCode.OK);
        Assert.Equal(w.Noura, list.GetProperty("items").EnumerateArray().Single().GetProperty("userId").GetGuid());
        Assert.Empty((await Send(ahmed, HttpMethod.Get, $"{Edu}/branches/{Riyadh}/teachers?diagnosisId={draft}", null, HttpStatusCode.OK))
            .GetProperty("items").EnumerateArray());

        // Diagnosis asks Education for the usage and refuses the delete.
        JsonElement usage = await Send(ahmed, HttpMethod.Get, $"{Api}/diagnoses/{autism}/usage", null, HttpStatusCode.OK);
        Assert.Contains(usage.EnumerateArray(), u => u.GetProperty("count").GetInt32() == 1);
        await Send(ahmed, HttpMethod.Delete, $"{Api}/diagnoses/{autism}", null, HttpStatusCode.Conflict);

        // A kept link stays valid after the diagnosis is deactivated.
        await Send(ahmed, HttpMethod.Post, $"{Api}/diagnoses/{autism}/deactivate", null, HttpStatusCode.OK);
        await Send(ahmed, HttpMethod.Put, url, Spec(autism), HttpStatusCode.OK);

        // Removing the link frees the diagnosis.
        await Send(ahmed, HttpMethod.Put, url, Spec(), HttpStatusCode.OK);
        await Send(ahmed, HttpMethod.Delete, $"{Api}/diagnoses/{autism}", null, HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task GroupsAndProgrammes_UseDiagnosisCategories_AndTheCategoryCannotBeDeletedWhileUsed()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid cat = await CategoryAsync(ahmed, "NDD");
        Guid closed = await CategoryAsync(ahmed, "OLD");
        await Send(ahmed, HttpMethod.Post, $"{Api}/categories/{closed}/status", new { active = false }, HttpStatusCode.OK);

        // A group names the category; an unknown or inactive one is refused.
        Guid group = Id(await Send(ahmed, HttpMethod.Post, $"{Edu}/branches/{Riyadh}/groups",
            new { academicYearId = w.Year, code = "1C", nameAr = "الأول ج", nameEn = "1C", gradeId = w.G1, diagnosisCategoryIds = new[] { cat } },
            HttpStatusCode.Created));
        JsonElement details = await Send(ahmed, HttpMethod.Get, $"{Edu}/branches/{Riyadh}/groups/{group}", null, HttpStatusCode.OK);
        Assert.Equal(cat, details.GetProperty("diagnosisCategoryIds").EnumerateArray().Single().GetGuid());
        await Send(ahmed, HttpMethod.Post, $"{Edu}/branches/{Riyadh}/groups",
            new { academicYearId = w.Year, code = "1D", nameAr = "الأول د", nameEn = "1D", gradeId = w.G1, diagnosisCategoryIds = new[] { closed } },
            HttpStatusCode.BadRequest);
        await Send(ahmed, HttpMethod.Post, $"{Edu}/branches/{Riyadh}/groups",
            new { academicYearId = w.Year, code = "1E", nameAr = "الأول هـ", nameEn = "1E", gradeId = w.G1, diagnosisCategoryIds = new[] { Guid.NewGuid() } },
            HttpStatusCode.BadRequest);

        // A programme links to categories and specialisations.
        Guid speech = Id(await Send(ahmed, HttpMethod.Post, $"{Edu}/specializations", new { code = "SLP", nameAr = "تخاطب", nameEn = "Speech" }, HttpStatusCode.Created));
        Guid program = Id(await Send(ahmed, HttpMethod.Post, $"{Edu}/programs",
            new { code = "AUTP", nameAr = "برنامج التوحد", nameEn = "Autism programme", links = new { diagnosisCategories = new[] { cat }, specializations = new[] { speech } } },
            HttpStatusCode.Created));
        JsonElement links = (await Send(ahmed, HttpMethod.Get, $"{Edu}/programs/{program}", null, HttpStatusCode.OK)).GetProperty("links");
        Assert.Equal(cat, links.GetProperty("diagnosisCategories").EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.Equal(speech, links.GetProperty("specializations").EnumerateArray().Single().GetProperty("id").GetGuid());

        // The category is used by both, so it stays.
        JsonElement problem = await Send(ahmed, HttpMethod.Delete, $"{Api}/categories/{cat}", null, HttpStatusCode.Conflict);
        Assert.Equal(["education.group.diagnosis_categories", "education.program.diagnosis_categories"], Kinds(problem).Order());

        // The specialisation is used by the programme, so it stays too.
        await Send(ahmed, HttpMethod.Delete, $"{Edu}/specializations/{speech}", null, HttpStatusCode.Conflict);
    }
}
