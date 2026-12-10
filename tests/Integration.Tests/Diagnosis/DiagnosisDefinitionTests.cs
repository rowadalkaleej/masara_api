using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Npgsql;

namespace Integration.Tests.Diagnosis;

/// <summary>Diagnosis plan A2: categories and diagnoses in dedicated tables, and the move from the Catalog.</summary>
public sealed class DiagnosisDefinitionTests(ApiFactory factory) : AcceptanceBase(factory)
{
    internal const string Api = "/api/v1/diagnosis";

    internal static async Task<JsonElement> PostAsync(HttpClient client, string path, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(TestApi.Url($"{Api}/{path}"), body);
        Assert.True(response.StatusCode == expected, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response.StatusCode == HttpStatusCode.NoContent ? default : await response.ReadAsync<JsonElement>();
    }

    internal static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    /// <summary>A category and an active diagnosis with a severity scale, a sub-type and a number field (per ear).</summary>
    internal static async Task<JsonElement> DiagnosisAsync(HttpClient client, string code, string? categoryCode = null)
    {
        JsonElement category = await PostAsync(client, "categories", new { code = categoryCode ?? code + "-CAT", nameAr = "فئة " + code, nameEn = "Category " + code });
        return await PostAsync(client, "diagnoses", new
        {
            code, nameAr = "تشخيص " + code, nameEn = "Diagnosis " + code, categoryId = Id(category),
            codes = new[] { new { system = "ICD11", code = "6A02" } },
            subtypes = new[] { new { code = "TYPE-A", nameAr = "نوع أ", nameEn = "Type A" } },
            scales = new[]
            {
                new
                {
                    code = "SEV", nameAr = "الشدة", nameEn = "Severity", required = true,
                    levels = new[] { new { code = "MILD", nameAr = "بسيط", nameEn = "Mild", value = 1 }, new { code = "SEVERE", nameAr = "شديد", nameEn = "Severe", value = 2 } },
                },
            },
            fields = new object[]
            {
                new { code = "IQ", nameAr = "معامل الذكاء", nameEn = "IQ", kind = "Number", min = 0, max = 200, required = true },
                new { code = "DB", nameAr = "درجة الفقد", nameEn = "Hearing loss", kind = "Number", unit = "dB", perSide = "Ear" },
            },
        });
    }

    [Fact]
    public async Task Categories_FormATreeOfThreeLevels_AndRefuseCycles()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid root = Id(await PostAsync(ahmed, "categories", new { code = "NDD", nameAr = "النمائية", nameEn = "Neurodevelopmental" }));
        Guid child = Id(await PostAsync(ahmed, "categories", new { code = "ASD-CAT", nameAr = "طيف", nameEn = "Autism spectrum", parentId = root }));
        Guid grandchild = Id(await PostAsync(ahmed, "categories", new { code = "ASD-SUB", nameAr = "فرعي", nameEn = "Sub", parentId = child }));
        await PostAsync(ahmed, "categories", new { code = "TOO-DEEP", nameAr = "عميق", nameEn = "Deep", parentId = grandchild }, HttpStatusCode.BadRequest);

        HttpResponseMessage cycle = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/categories/{root}"), new { code = "NDD", nameAr = "النمائية", nameEn = "Neurodevelopmental", parentId = child });
        Assert.Equal(HttpStatusCode.BadRequest, cycle.StatusCode);
        HttpResponseMessage recode = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/categories/{root}"), new { code = "OTHER", nameAr = "س", nameEn = "X" });
        Assert.Equal(HttpStatusCode.Conflict, recode.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/categories/{root}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/categories/{grandchild}"))).StatusCode);
    }

    [Fact]
    public async Task Diagnoses_KeepChildIds_OnUpdate_AndCodesAreImmutable()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement created = await DiagnosisAsync(ahmed, "ASD");
        Guid id = Id(created);
        Guid subtype = created.GetProperty("subtypes")[0].GetProperty("id").GetGuid();
        Guid level = created.GetProperty("scales")[0].GetProperty("levels")[0].GetProperty("id").GetGuid();
        Assert.Equal("6A02", created.GetProperty("codes")[0].GetProperty("code").GetString());

        // Sent back by code only: the ids stay.
        HttpResponseMessage updated = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/diagnoses/{id}"), new
        {
            code = "ASD", nameAr = "اضطراب طيف التوحد", nameEn = "Autism", categoryId = created.GetProperty("categoryId").GetGuid(),
            subtypes = new[] { new { code = "TYPE-A", nameAr = "نوع أ", nameEn = "Type A (renamed)" } },
            scales = new[]
            {
                new { code = "SEV", nameAr = "الشدة", nameEn = "Severity", levels = new[] { new { code = "MILD", nameAr = "بسيط", nameEn = "Mild", value = 1 } } },
            },
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        JsonElement after = await updated.ReadAsync<JsonElement>();
        Assert.Equal(subtype, after.GetProperty("subtypes")[0].GetProperty("id").GetGuid());
        Assert.Equal(level, after.GetProperty("scales")[0].GetProperty("levels")[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("reviewedAt").ValueKind);

        HttpResponseMessage recode = await ahmed.PutAsJsonAsync(TestApi.Url($"{Api}/diagnoses/{id}"),
            new { code = "AUT", nameAr = "س", nameEn = "X", categoryId = created.GetProperty("categoryId").GetGuid() });
        Assert.Equal(HttpStatusCode.Conflict, recode.StatusCode);

        // A choice field needs options; a number field must not have them.
        await PostAsync(ahmed, "diagnoses", new
        {
            code = "BAD", nameAr = "س", nameEn = "X", categoryId = created.GetProperty("categoryId").GetGuid(),
            fields = new[] { new { code = "PICK", nameAr = "اختيار", nameEn = "Pick", kind = "Choice" } },
        }, HttpStatusCode.BadRequest);

        JsonElement reviewed = await PostAsync(ahmed, $"diagnoses/{id}/review", new { }, HttpStatusCode.OK);
        Assert.NotEqual(JsonValueKind.Null, reviewed.GetProperty("reviewedAt").ValueKind);
        JsonElement list = await (await ahmed.GetAsync(TestApi.Url($"{Api}/diagnoses?search=autism"))).ReadAsync<JsonElement>();
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task BranchManager_ReadsDiagnoses_ButCannotDefineThem()
    {
        using HttpClient ahmed = await AhmedAsync();
        JsonElement created = await DiagnosisAsync(ahmed, "ADHD");
        using HttpClient sara = await SaraAsync();
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"{Api}/diagnoses/{Id(created)}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsJsonAsync(TestApi.Url($"{Api}/categories"), new { code = "X1", nameAr = "س", nameEn = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsync(TestApi.Url($"{Api}/diagnoses/{Id(created)}/review"), null)).StatusCode);
    }

    [Fact]
    public async Task CatalogDiagnoses_MoveWithTheirIds_AuditAndPermission()
    {
        var category = Guid.CreateVersion7();
        var diagnosis = Guid.CreateVersion7();
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await ExecAsync(connection, $"""
            INSERT INTO catalog.definitions ("Id", "Type", "Code", "NameAr", "NameEn", "ParentId", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt")
            VALUES ('{category}', 'catalog.diagnosis_category', 'OLD-CAT', 'قديم', 'Old', NULL, 1, 0, '{"{}"}', '{"{}"}', 1, now()),
                   ('{diagnosis}', 'catalog.diagnosis', 'OLD-DX', 'تشخيص قديم', 'Old diagnosis', '{category}', 1, 1,
                    '{"{"}"classificationSystem": "ICD10", "classificationCode": "F84.0"{"}"}', '{"{}"}', 1, now());
            INSERT INTO shared.audit_logs (id, action, entity_name, entity_id, module, timestamp)
            VALUES (gen_random_uuid(), 0, 'ReferenceDefinition', '{diagnosis}', 'catalog', now());
            """);
        string sql = (string)Type.GetType("Diagnosis.Infrastructure.Persistence.Migrations._20261210170126_MoveDiagnosesFromCatalog, Diagnosis.Infrastructure", true)!
            .GetField("Sql", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        await ExecAsync(connection, sql);
        await ExecAsync(connection, sql);

        using HttpClient ahmed = await AhmedAsync();
        JsonElement moved = await (await ahmed.GetAsync(TestApi.Url($"{Api}/diagnoses/{diagnosis}"))).ReadAsync<JsonElement>();
        Assert.Equal("OLD-DX", moved.GetProperty("code").GetString());
        Assert.False(moved.GetProperty("isActive").GetBoolean());
        Assert.Equal(category, moved.GetProperty("categoryId").GetGuid());
        Assert.Equal("F84.0", moved.GetProperty("codes")[0].GetProperty("code").GetString());
        Assert.Equal(0L, await ScalarAsync(connection, $"SELECT count(*) FROM catalog.definitions WHERE \"Id\" IN ('{category}', '{diagnosis}')"));
        Assert.Equal(1L, await ScalarAsync(connection, $"SELECT count(*) FROM shared.audit_logs WHERE entity_id = '{diagnosis}' AND module = 'diagnosis' AND entity_name = 'DiagnosisDefinition'"));
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT count(*) FROM identity.role_permissions WHERE \"PermissionCode\" = 'catalog.diagnoses.manage'"));
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using NpgsqlCommand command = new(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
