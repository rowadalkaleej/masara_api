using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Integration.Tests.Diagnosis.DiagnosisDefinitionTests;

namespace Integration.Tests.Diagnosis;

/// <summary>Diagnosis plan A4 (care team, access) and A5 (student diagnoses, files, profile). Made-up data.</summary>
public sealed class StudentDiagnosisTests(ApiFactory factory) : AcceptanceBase(factory)
{
    internal static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n% test report\n1 0 obj << >> endobj\ntrailer << >>\n%%EOF\n");

    internal static string Student(Guid id) => $"{Dx}/students/{id}";

    internal static async Task<JsonElement> UploadAsync(HttpClient client, Guid student, Guid record, byte[] content, string name = "report.pdf",
        HttpStatusCode expected = HttpStatusCode.Created)
    {
        using MultipartFormDataContent form = new();
        ByteArrayContent file = new(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", name);
        form.Add(new StringContent("Report"), "kind");
        HttpResponseMessage response = await client.PostAsync(TestApi.Url($"{Student(student)}/diagnoses/{record}/attachments"), form);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, text);
        return text.Length == 0 ? default : JsonElement.Parse(text);
    }

    /// <summary>A confirmed diagnosis with a report file, recorded by the supervisor (Ahmed).</summary>
    internal static async Task<Guid> ConfirmedAsync(HttpClient ahmed, Guid student, JsonElement diagnosis)
    {
        (Guid scale, _, Guid iq, _) = DxWorld.Ids(diagnosis);
        JsonElement record = await PostAsync(ahmed, $"students/{student}/diagnoses", new
        {
            status = "UnderAssessment",
            input = new
            {
                diagnosisId = Id(diagnosis), diagnosedOn = "2025-01-10", sourceType = "GovernmentHospital",
                severities = new[] { new { scaleId = scale, value = 1 } }, values = new[] { new { fieldId = iq, number = 65 } },
            },
        });
        await UploadAsync(ahmed, student, Id(record), Pdf);
        await PostAsync(ahmed, $"students/{student}/diagnoses/{Id(record)}/status", new { to = "Confirmed" }, HttpStatusCode.OK);
        return Id(record);
    }

    [Fact]
    public async Task TransferredStudent_DiagnosesAndRunningEvaluationFollowToTheNewBranch()
    {
        // Review finding 1: after a transfer the old branch's reports stop listing the student and the new branch's list it.
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        await ConfirmedAsync(ahmed, w.StudentA, w.Asd);
        JsonElement evaluation = await EvaluationTests.StartAsync(ahmed, w.StudentA, "INITIAL");

        async Task<int> CountAsync(Guid branch) =>
            (await (await ahmed.GetAsync(TestApi.Url($"{Dx}/branches/{branch}/reports/students"))).ReadAsync<JsonElement>()).GetProperty("totalCount").GetInt32();

        Assert.Equal(1, await CountAsync(Riyadh));
        Assert.Equal(0, await CountAsync(Jeddah));

        HttpResponseMessage moved = await ahmed.PostAsJsonAsync(TestApi.Url($"/api/v1/students/{w.StudentA}/transfer"),
            new { toBranchId = Jeddah, gradeId = w.School.G1, groupId = w.School.GroupJ });
        Assert.True(moved.IsSuccessStatusCode, await moved.Content.ReadAsStringAsync());
        await Factory.ProcessOutboxAsync();

        Assert.Equal(0, await CountAsync(Riyadh));
        Assert.Equal(1, await CountAsync(Jeddah));
        JsonElement again = await (await ahmed.GetAsync(TestApi.Url($"{Dx}/evaluations/{Id(evaluation)}"))).ReadAsync<JsonElement>();
        Assert.Equal(Jeddah, again.GetProperty("branchId").GetGuid());
    }

    [Fact]
    public async Task CareTeam_AndTeaching_DecideWhoSeesTheStudent()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);
        using HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);

        // Mohamed (specialist) sees the student only once on the care team; Noura sees the student she teaches only.
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses"))).StatusCode);
        JsonElement mohamedId = (await (await ahmed.GetAsync(TestApi.Url($"{Student(w.StudentA)}/care-team/candidates?search=mohamed"))).ReadAsync<JsonElement>())[0];
        JsonElement member = await PostAsync(ahmed, $"students/{w.StudentA}/care-team",
            new { userId = mohamedId.GetProperty("userId").GetGuid(), disciplineId = w.Metrics.Discipline("Psychology"), role = "Lead" });
        await PostAsync(ahmed, $"students/{w.StudentA}/care-team", new { userId = mohamedId.GetProperty("userId").GetGuid(), disciplineId = w.Metrics.Discipline("Psychology") }, HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Student(w.StudentB)}/diagnoses"))).StatusCode);

        JsonElement rights = await (await noura.GetAsync(TestApi.Url($"{Student(w.StudentA)}/rights"))).ReadAsync<JsonElement>();
        Assert.True(rights.GetProperty("canView").GetBoolean());
        Assert.True(rights.GetProperty("limited").GetBoolean());
        Assert.True(rights.GetProperty("canSuggest").GetBoolean());
        Assert.False(rights.GetProperty("canManage").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Student(w.StudentB)}/rights"))).StatusCode);

        // Teachers of the group join as subject teachers; filling twice adds nobody twice.
        JsonElement team = await PostAsync(ahmed, $"students/{w.StudentA}/care-team/fill-from-teaching", new { }, HttpStatusCode.OK);
        Assert.Contains(team.EnumerateArray(), m => m.GetProperty("userId").GetGuid() == w.School.Noura && m.GetProperty("disciplineCode").GetString() == "SUBJ");
        JsonElement again = await PostAsync(ahmed, $"students/{w.StudentA}/care-team/fill-from-teaching", new { }, HttpStatusCode.OK);
        Assert.Equal(team.GetArrayLength(), again.GetArrayLength());

        // Sara manages no care team; removing the member hides the student again.
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PostAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/care-team"),
            new { userId = w.School.Noura, disciplineId = w.Metrics.Discipline("Behaviour") })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"{Student(w.StudentA)}/care-team/{Id(member)}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses"))).StatusCode);
    }

    [Fact]
    public async Task Diagnoses_FollowTheStatusMachine_WithReportFilesAndOnePrimary()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        using HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);
        (Guid scale, _, Guid iq, Guid db) = DxWorld.Ids(w.Asd);

        // A teacher records a suspected diagnosis only.
        await PostAsync(noura, $"students/{w.StudentA}/diagnoses", new { status = "UnderAssessment", input = new { diagnosisId = w.AsdId } }, HttpStatusCode.Forbidden);
        JsonElement suspected = await PostAsync(noura, $"students/{w.StudentA}/diagnoses", new { input = new { diagnosisId = w.AsdId } });
        Assert.Equal("Suspected", suspected.GetProperty("status").GetString());
        Assert.True(suspected.GetProperty("limited").GetBoolean());
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses", new { input = new { diagnosisId = w.AsdId } }, HttpStatusCode.Conflict);
        Guid record = Id(suspected);

        // Values are checked against the definition: a per-ear field needs a side, a number its range.
        HttpResponseMessage noSide = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"),
            new { diagnosisId = w.AsdId, values = new[] { new { fieldId = db, number = 40 } } });
        Assert.Equal(HttpStatusCode.BadRequest, noSide.StatusCode);
        HttpResponseMessage range = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"),
            new { diagnosisId = w.AsdId, values = new[] { new { fieldId = iq, number = 400 } } });
        Assert.Equal(HttpStatusCode.BadRequest, range.StatusCode);
        HttpResponseMessage severity = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"),
            new { diagnosisId = w.AsdId, severities = new[] { new { scaleId = scale, value = 4 } } });
        Assert.Equal(HttpStatusCode.BadRequest, severity.StatusCode);

        // Confirming needs the date, the required scale and field, and a report file; only the verifier confirms.
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/status", new { to = "UnderAssessment" }, HttpStatusCode.OK);
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/status", new { to = "Confirmed" }, HttpStatusCode.Conflict);
        HttpResponseMessage filled = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"), new
        {
            diagnosisId = w.AsdId, diagnosedOn = "2025-01-10", reevaluateOn = "2027-01-10",
            severities = new[] { new { scaleId = scale, value = 1 } },
            values = new object[] { new { fieldId = iq, number = 70 }, new { fieldId = db, side = "Right", number = 40 } },
            tests = new[] { new { instrument = "Stanford-Binet 5", result = "70" } },
        });
        Assert.True(filled.StatusCode == HttpStatusCode.OK, await filled.Content.ReadAsStringAsync());
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/status", new { to = "Confirmed" }, HttpStatusCode.Conflict);
        await UploadAsync(ahmed, w.StudentA, record, Encoding.ASCII.GetBytes("MZ this is not a report"), "report.exe", HttpStatusCode.BadRequest);
        JsonElement file = await UploadAsync(ahmed, w.StudentA, record, Pdf);
        Assert.Equal("application/pdf", file.GetProperty("contentType").GetString());
        JsonElement confirmed = await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/status", new { to = "Confirmed" }, HttpStatusCode.OK);
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        Assert.Equal(3, confirmed.GetProperty("history").GetArrayLength());
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/status", new { to = "Suspected" }, HttpStatusCode.Conflict);

        // A scale a student holds a value of cannot be removed: by the handler, and by the database's foreign key.
        HttpResponseMessage dropScale = await ahmed.PutAsJsonAsync(TestApi.Url($"{DiagnosisDefinitionTests.Dx}/diagnoses/{w.AsdId}"),
            new { code = "ASD", nameAr = "س", nameEn = "X", categoryId = w.Asd.GetProperty("categoryId").GetGuid(), scales = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Conflict, dropScale.StatusCode);
        await using (NpgsqlConnection sql = new(Factory.ConnectionString))
        {
            await sql.OpenAsync();
            await using NpgsqlCommand delete = new($"DELETE FROM diagnosis.diagnosis_severity_scales WHERE \"Id\" = '{scale}'", sql);
            PostgresException fk = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, fk.SqlState);
        }

        // One primary per student.
        Guid second = await ConfirmedAsync(ahmed, w.StudentA, w.Adhd);
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/primary", new { primary = true }, HttpStatusCode.OK);
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{second}/primary", new { primary = true }, HttpStatusCode.OK);
        JsonElement list = await (await ahmed.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses"))).ReadAsync<JsonElement>();
        Assert.Single(list.EnumerateArray(), d => d.GetProperty("isPrimary").GetBoolean());

        // The file: the branch manager downloads it; the teacher sees no files and no details.
        HttpResponseMessage download = await sara.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}/attachments/{Id(file)}"));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(Pdf, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}/attachments/{Id(file)}"))).StatusCode);
        JsonElement teacherView = await (await noura.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"))).ReadAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, teacherView.GetProperty("details").ValueKind);
        Assert.Empty(teacherView.GetProperty("attachments").EnumerateArray());

        // Re-evaluation keeps both records; the old one no longer applies.
        JsonElement next = await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/reevaluate", new { reason = "Report expired" }, HttpStatusCode.OK);
        Assert.Equal("UnderAssessment", next.GetProperty("status").GetString());
        Assert.Equal(record, next.GetProperty("replacesId").GetGuid());
        JsonElement old = await (await ahmed.GetAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"))).ReadAsync<JsonElement>();
        Assert.Equal("NoLongerApplies", old.GetProperty("status").GetString());

        // Every change is in the audit trail.
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand count = new("SELECT count(*) FROM shared.audit_logs WHERE module = 'diagnosis' AND entity_name = 'StudentDiagnosis'", connection);
        Assert.True((long)(await count.ExecuteScalarAsync())! > 0);
    }

    [Fact]
    public async Task DisabilityProfile_UsesNoorCategories_AndIsHiddenFromTeachers()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        using HttpClient noura = await w.School.NouraAsync(Factory, Riyadh);
        HttpResponseMessage set = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/disability-profile"),
            new { disabilityCardNumber = "DC-123", familyHistory = true, familyHistoryRelation = "Cousin", chronicConditions = "Asthma" });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        HttpResponseMessage badNoor = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/disability-profile"), new { noorCategoryId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, badNoor.StatusCode);
        JsonElement profile = await (await sara.GetAsync(TestApi.Url($"{Student(w.StudentA)}/disability-profile"))).ReadAsync<JsonElement>();
        Assert.Equal("DC-123", profile.GetProperty("disabilityCardNumber").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Student(w.StudentA)}/disability-profile"))).StatusCode);
    }

    [Fact]
    public async Task Reports_ListDiagnosedStudents_AndReevaluationsDue()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        DxWorld w = await DxWorld.CreateAsync(ahmed, sara, Riyadh, Jeddah);
        Guid record = await ConfirmedAsync(ahmed, w.StudentA, w.Asd);
        await ConfirmedAsync(ahmed, w.StudentB, w.Adhd);
        await PostAsync(ahmed, $"students/{w.StudentA}/diagnoses/{record}/primary", new { primary = true }, HttpStatusCode.OK);

        JsonElement all = await (await sara.GetAsync(TestApi.Url($"{Dx}/branches/{Riyadh}/reports/students"))).ReadAsync<JsonElement>();
        Assert.Equal(2, all.GetProperty("totalCount").GetInt32());
        JsonElement asd = await (await sara.GetAsync(TestApi.Url($"{Dx}/branches/{Riyadh}/reports/students?diagnosisId={w.AsdId}&pageSize=1"))).ReadAsync<JsonElement>();
        Assert.Equal(1, asd.GetProperty("totalCount").GetInt32());
        JsonElement primary = await (await sara.GetAsync(TestApi.Url($"{Dx}/branches/{Riyadh}/reports/students?primaryOnly=true"))).ReadAsync<JsonElement>();
        Assert.Equal(w.StudentA, primary.GetProperty("items")[0].GetProperty("studentId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Dx}/branches/{Jeddah}/reports/students"))).StatusCode);

        (Guid scale, _, Guid iq, _) = DxWorld.Ids(w.Asd);
        string soon = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        HttpResponseMessage due = await ahmed.PutAsJsonAsync(TestApi.Url($"{Student(w.StudentA)}/diagnoses/{record}"), new
        {
            diagnosisId = w.AsdId, diagnosedOn = "2025-01-10", reevaluateOn = soon,
            severities = new[] { new { scaleId = scale, value = 1 } }, values = new[] { new { fieldId = iq, number = 65 } },
        });
        Assert.Equal(HttpStatusCode.OK, due.StatusCode);
        JsonElement dueList = await (await sara.GetAsync(TestApi.Url($"{Dx}/branches/{Riyadh}/reports/reevaluation-due?withinDays=30"))).ReadAsync<JsonElement>();
        Assert.Single(dueList.EnumerateArray());

        // The daily job reminds once (the default reminder window is 30 days); a second run sends nothing more.
        Assert.Equal(1L, await RunReminderJobAsync());
        Assert.Equal(0L, await RunReminderJobAsync());
    }

    /// <summary>Runs the re-evaluation reminder job and counts the records it newly marked as reminded.</summary>
    private async Task<long> RunReminderJobAsync()
    {
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        const string Sql = "SELECT count(*) FROM diagnosis.student_diagnoses WHERE \"LastReminderOn\" IS NOT NULL";
        await using NpgsqlCommand before = new(Sql, connection);
        long count = (long)(await before.ExecuteScalarAsync())!;
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<BuildingBlocks.Jobs.IPeriodicJob>().Single(j => j.Name == "diagnosis.reevaluation-reminders")
                .RunAsync(CancellationToken.None);
        }

        await using NpgsqlCommand after = new(Sql, connection);
        return (long)(await after.ExecuteScalarAsync())! - count;
    }
}
