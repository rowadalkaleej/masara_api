using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Npgsql;

namespace Integration.Tests.EducationalFoundation;

/// <summary>
/// Stages, grades, subjects and programs in their own tables (plan dedicated-education-tables): the same HTTP contract,
/// typed columns and foreign keys underneath, and a wrong-type id refused as a validation error, never a 500.
/// </summary>
public sealed class DedicatedTablesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";

    private static async Task<JsonElement> PostAsync(HttpClient client, string url, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url(url), body);
        Assert.True(response.StatusCode == expected, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<JsonElement>();
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    [Fact]
    public async Task Definitions_LandInTheirOwnTables_WithTheSameJsonShape()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid stage = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "EARLY", nameAr = "الطفولة المبكرة", nameEn = "Early childhood", attributes = new { ageMinMonths = 36, ageMaxMonths = 72 } }));
        Guid grade = Id(await PostAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage }));
        Guid subject = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" }));
        Guid program = Id(await PostAsync(ahmed, $"{Api}/programs", new
        {
            code = "EIP", nameAr = "التدخل المبكر", nameEn = "Early intervention",
            attributes = new { objectives = new { ar = "أهداف", en = "Goals" }, duration = new { value = 6, unit = "Months" } },
            links = new { stages = new[] { stage }, grades = new[] { grade }, subjects = new[] { subject } },
        }));

        Assert.Equal(72, await Factory.ScalarAsync<int>("select \"AgeMaxMonths\" from education.stages where \"Id\" = @id", ("id", stage)));
        Assert.Equal(stage, await Factory.ScalarAsync<Guid>("select \"StageId\" from education.grades where \"Id\" = @id", ("id", grade)));
        Assert.Equal((short)1, await Factory.ScalarAsync<short>("select \"DurationUnit\" from education.programs where \"Id\" = @id", ("id", program)));
        Assert.Equal(3L, await Factory.ScalarAsync<long>(
            "select (select count(*) from education.program_stages) + (select count(*) from education.program_grades) + (select count(*) from education.program_subjects)"));

        JsonElement read = await (await ahmed.GetAsync(TestApi.Url($"{Api}/programs/{program}"))).ReadAsync<JsonElement>();
        Assert.Equal("Months", read.GetProperty("attributes").GetProperty("duration").GetProperty("unit").GetString());
        Assert.Equal(6, read.GetProperty("attributes").GetProperty("duration").GetProperty("value").GetInt32());
        Assert.Equal("Goals", read.GetProperty("attributes").GetProperty("objectives").GetProperty("en").GetString());
        Assert.Equal(grade, read.GetProperty("links").GetProperty("grades")[0].GetProperty("id").GetGuid());
        JsonElement gradeRead = await (await ahmed.GetAsync(TestApi.Url($"{Api}/grades/{grade}"))).ReadAsync<JsonElement>();
        Assert.Equal(stage, gradeRead.GetProperty("parentId").GetGuid());

        // The audit names the entity by its own type now.
        Assert.Equal("Program", await Factory.ScalarAsync<string>(
            "select entity_name from shared.audit_logs where entity_id::text = @id limit 1", ("id", program.ToString())));

        // An offering of a grade fills the grade column; DefinitionId is computed from it.
        using HttpClient sara = await SaraAsync();
        HttpResponseMessage offered = await sara.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/offerings"), new { kind = "Grade", definitionId = grade });
        Assert.Equal(HttpStatusCode.OK, offered.StatusCode);
        Assert.Equal(grade, await Factory.ScalarAsync<Guid>("select \"GradeId\" from education.branch_offerings where \"DefinitionId\" = @id", ("id", grade)));
    }

    [Fact]
    public async Task AnIdOfAnotherType_IsAValidationError()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid subject = Id(await PostAsync(ahmed, $"{Api}/subjects", new { code = "MATH", nameAr = "الرياضيات", nameEn = "Mathematics" }));

        HttpResponseMessage grade = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/grades"), new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = subject });
        Assert.Equal(HttpStatusCode.BadRequest, grade.StatusCode);

        HttpResponseMessage program = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/programs"),
            new { code = "EIP", nameAr = "التدخل", nameEn = "Intervention", links = new { grades = new[] { subject } } });
        Assert.Equal(HttpStatusCode.BadRequest, program.StatusCode);

        using HttpClient sara = await SaraAsync();
        HttpResponseMessage offering = await sara.PutAsJsonAsync(TestApi.Url($"{Api}/branches/{Riyadh}/offerings"), new { kind = "Grade", definitionId = subject });
        Assert.True(offering.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, $"{(int)offering.StatusCode}");
    }

    [Fact]
    public async Task RangesAndUse_AreGuarded()
    {
        using HttpClient ahmed = await AhmedAsync();
        HttpResponseMessage ages = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/stages"),
            new { code = "BAD", nameAr = "خطأ", nameEn = "Bad", attributes = new { ageMinMonths = 72, ageMaxMonths = 36 } });
        Assert.Equal(HttpStatusCode.BadRequest, ages.StatusCode);
        HttpResponseMessage duration = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/programs"),
            new { code = "LONG", nameAr = "طويل", nameEn = "Long", attributes = new { duration = new { value = 500, unit = "Weeks" } } });
        Assert.Equal(HttpStatusCode.BadRequest, duration.StatusCode);

        // The tables check the same ranges themselves.
        Guid company = await Factory.ScalarAsync<Guid>("select \"CompanyId\" from organization.branches where \"Id\" = @id", ("id", Riyadh));
        await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            "insert into education.stages (\"Id\", \"CompanyId\", \"Code\", \"NameAr\", \"NameEn\", \"Sequence\", \"Status\", \"CreatedAt\", \"AgeMinMonths\", \"AgeMaxMonths\")"
            + " values (gen_random_uuid(), @c, 'RAW', 'خام', 'Raw', 1, 0, now(), 72, 36)", ("c", company)));
        await Assert.ThrowsAsync<PostgresException>(() => Factory.ExecuteAsync(
            "insert into education.programs (\"Id\", \"CompanyId\", \"Code\", \"NameAr\", \"NameEn\", \"Sequence\", \"Status\", \"CreatedAt\", \"Links\", \"DurationValue\")"
            + " values (gen_random_uuid(), @c, 'RAW', 'خام', 'Raw', 1, 0, now(), '{}', 6)", ("c", company)));

        // A grade a program uses cannot be deleted, and its stage cannot be deleted while it has grades.
        Guid stage = Id(await PostAsync(ahmed, $"{Api}/stages", new { code = "EARLY", nameAr = "مبكرة", nameEn = "Early" }));
        Guid grade = Id(await PostAsync(ahmed, $"{Api}/grades", new { code = "G1", nameAr = "الأول", nameEn = "Grade 1", parentId = stage }));
        await PostAsync(ahmed, $"{Api}/programs", new { code = "EIP", nameAr = "التدخل", nameEn = "Intervention", links = new { grades = new[] { grade } } });
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/grades/{grade}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/stages/{stage}"))).StatusCode);
    }
}
