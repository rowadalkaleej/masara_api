using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Diagnosis;

/// <summary>
/// What the tests of a student's diagnosis share: Salem, a student in Riyadh, the Supervisors around him and a small
/// medical catalog. Huda is a Supervisor in Riyadh, Omar in Jeddah, Layla the Head Supervisor, Ahmed the Organization
/// Administrator. All values are made up.
/// </summary>
public abstract class DiagnosisTestBase(ApiFactory factory) : AcceptanceBase(factory)
{
    protected const string Supervisor = "branch_special_education_supervisor";
    protected const string HeadSupervisor = "special_education_supervisor";
    protected const string BranchManager = "branch_manager";
    protected const string AcademicCoordinator = "academic_coordinator";
    protected const string Teacher = "teacher";
    protected const string Specialist = "specialist";
    protected const string Students = "/api/v1/students";
    protected const string Catalog = "/api/v1/catalog";
    protected const string Diagnosis = "/api/v1/diagnosis";
    protected const string SalemsIdNumber = "1800000001";

    /// <summary>The phone of the guardian Salem is registered with.</summary>
    protected const string SalemsPhone = "0580000001";

    protected static readonly byte[] Pdf = "%PDF-1.7 made up"u8.ToArray();

    internal async Task<DiagnosisWorld> WorldAsync()
    {
        HttpClient ahmed = await AhmedAsync();
        Guid salem = await RegisterAsync(ahmed, Riyadh, SalemsIdNumber);
        HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        return new DiagnosisWorld(
            ahmed, await StaffAsync(ahmed, "huda", Supervisor, Riyadh), await StaffAsync(ahmed, "omar", Supervisor, Jeddah), layla,
            salem, await CreateCatalogAsync(layla));
    }

    protected Task<HttpClient> MohamedAsync() => Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Riyadh);

    /// <summary>Signs in the guardian a student was registered with, by the code sent to their phone.</summary>
    protected async Task<HttpClient> GuardianAsync(string phone)
    {
        const string auth = "/api/v1/identity/auth/login/phone";
        HttpClient client = Factory.CreateClient();
        await SendAsync(client, HttpMethod.Post, $"{auth}/code", new { phone }, HttpStatusCode.Accepted);
        string code = await Factory.Console.WaitForCodeAsync(phone[^2..]);
        JsonElement session = await SendAsync(client, HttpMethod.Post, $"{auth}/verify", new { phone, code }, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Text(session, "accessToken"));
        return client;
    }

    protected static async Task<Guid> RegisterAsync(HttpClient client, Guid branch, string idNumber) =>
        Id(await StudentFileTests.RegisterWithGuardianAsync(client, branch, await StudentFileTests.SaudiAsync(client), idNumber));

    /// <summary>Enrols the student in Riyadh and moves them to Jeddah.</summary>
    protected async Task MoveToJeddahAsync(HttpClient ahmed, Guid student)
    {
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        await SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);
    }

    protected static Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object? body, HttpStatusCode expected) =>
        SchoolWorld.SendAsync(client, method, url, body, expected);

    protected static Task<JsonElement> GetAsync(HttpClient client, string url) => SendAsync(client, HttpMethod.Get, url, null, HttpStatusCode.OK);

    /// <summary>The rows of a list that is read in pages.</summary>
    protected static async Task<JsonElement[]> ItemsAsync(HttpClient client, string url) =>
        [.. (await GetAsync(client, url)).GetProperty("items").EnumerateArray()];

    /// <summary>The body of the answer, which must have this status.</summary>
    protected static async Task<JsonElement> ReadAsync(Task<HttpResponseMessage> request, HttpStatusCode expected = HttpStatusCode.OK)
    {
        HttpResponseMessage response = await request;
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode} {text}");
        return JsonElement.Parse(text);
    }

    /// <summary>Sends the request with the version the client knows, null for none.</summary>
    protected static async Task<HttpResponseMessage> SendVersionedAsync(HttpClient client, HttpMethod method, string url, object? body, uint? version)
    {
        using HttpRequestMessage request = new(method, TestApi.Url(url)) { Content = body is null ? null : JsonContent.Create(body) };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await client.SendAsync(request);
    }

    protected static Task WithdrawAsync(HttpClient ahmed, Guid student) =>
        SendAsync(ahmed, HttpMethod.Put, $"{Students}/{student}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);

    protected static uint Version(JsonElement item) => item.GetProperty("version").GetUInt32();

    protected static string RecordsOf(Guid student) => $"{Diagnosis}/students/{student}/medical-diagnoses";

    protected static Task<JsonElement> AddAsync(HttpClient client, Guid student, object body) =>
        SendAsync(client, HttpMethod.Post, RecordsOf(student), body, HttpStatusCode.Created);

    protected static Task<JsonElement> PageAsync(HttpClient client, Guid student) =>
        SendAsync(client, HttpMethod.Get, RecordsOf(student), null, HttpStatusCode.OK);

    protected static JsonElement[] Records(JsonElement page) => [.. page.GetProperty("medicalDiagnoses").EnumerateArray()];

    protected static string Marking(Guid record) => $"{Diagnosis}/medical-diagnoses/{record}/no-longer-applies";

    protected static Task<HttpResponseMessage> MarkAsync(HttpClient client, JsonElement record) =>
        SendVersionedAsync(client, HttpMethod.Post, Marking(Id(record)), null, Version(record));

    protected static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    protected static string? Text(JsonElement item, string property) => item.GetProperty(property).GetString();

    protected static string DiagnosisUrl(Guid id) => $"{Diagnosis}/educational-diagnoses/{id}";

    /// <summary>A referral for the student, accepted: the educational diagnosis it started.</summary>
    protected static async Task<Guid> StartAsync(HttpClient supervisor, Guid student) => (await StartWithReferralAsync(supervisor, student)).Diagnosis;

    protected static async Task<(Guid Referral, Guid Diagnosis)> StartWithReferralAsync(HttpClient supervisor, Guid student)
    {
        Guid referral = Id(await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/referrals", new { studentId = student, report = "لا يتابع الدرس." }, HttpStatusCode.Created));
        JsonElement accepted = await SendAsync(supervisor, HttpMethod.Post, $"{Diagnosis}/referrals/{referral}/accept", null, HttpStatusCode.OK);
        return (referral, accepted.GetProperty("educationalDiagnosisId").GetGuid());
    }

    protected static async Task<HttpResponseMessage> TryConsentAsync(
        HttpClient client, Guid diagnosis, string date = "2026-10-01", string fileName = "consent.pdf", byte[]? content = null)
    {
        using MultipartFormDataContent form = new() { { new StringContent(date), "consentDate" }, { new ByteArrayContent(content ?? Pdf), "file", fileName } };
        return await client.PutAsync(TestApi.Url($"{DiagnosisUrl(diagnosis)}/consent"), form);
    }

    protected static string TeamOf(Guid student) => $"{Diagnosis}/students/{student}/care-team";

    protected static Task<JsonElement> AddMemberAsync(HttpClient client, Guid student, Guid userId) =>
        SendAsync(client, HttpMethod.Post, TeamOf(student), new { userId }, HttpStatusCode.Created);

    protected static Task RemoveMemberAsync(HttpClient client, Guid student, Guid user) =>
        SendAsync(client, HttpMethod.Post, $"{TeamOf(student)}/{user}/remove", null, HttpStatusCode.OK);

    // ---- medical files and what counts, shared by the tests of the files and of the guardian uploads

    /// <summary>Huda puts them on Salem's care team.</summary>
    internal async Task<Guid> JoinCareTeamAsync(DiagnosisWorld w, string email)
    {
        Guid userId = await Factory.UserIdAsync(email);
        await AddMemberAsync(w.Huda, w.Student, userId);
        return userId;
    }

    protected static string MarkOf(Guid student) => $"{Diagnosis}/students/{student}/report-mark";

    protected static async Task<bool> IsReportMissingAsync(HttpClient client, Guid student) =>
        (await SendAsync(client, HttpMethod.Get, MarkOf(student), null, HttpStatusCode.OK)).GetProperty("medicalReportMissing").GetBoolean();

    protected async Task DrainOutboxAsync()
    {
        for (int i = 0; await Factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where processed_utc is null") > 0; i++)
        {
            if (i == 20)
            {
                Assert.Fail("The outbox was not delivered: "
                    + await Factory.ScalarAsync<string>("select coalesce(string_agg(distinct type || ': ' || error, '; '), 'no error') from shared.outbox_messages where processed_utc is null"));
            }

            await Task.Delay(i == 0 ? 0 : 50);
            await Factory.ProcessOutboxAsync();
        }
    }

    /// <summary>The notifications of the one signed in, from one template.</summary>
    protected static async Task<JsonElement[]> ToldAsync(HttpClient client, string templateKey) =>
        [.. (await SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me", null, HttpStatusCode.OK)).GetProperty("page").GetProperty("items")
            .EnumerateArray().Where(n => Text(n, "templateKey") == templateKey)];

    protected async Task RunJobAsync(string name)
    {
        await using (AsyncServiceScope scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == name).RunAsync(CancellationToken.None);
        }

        await DrainOutboxAsync();
    }

    /// <summary>What someone was told from one template, after the clock moved on.</summary>
    protected async Task<JsonElement[]> ToldLaterAsync(string name, Guid? branch, string templateKey)
    {
        using HttpClient client = await Factory.SignInAsync($"{name}@masara.test", NewPassword, branch);
        return await ToldAsync(client, templateKey);
    }

    protected DateTimeOffset InRiyadh => Factory.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(3));

    /// <summary>The date in Riyadh so many days from the day the clock is on.</summary>
    protected string InDays(int days) => InRiyadh.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Moves the clock on to this hour in Riyadh, so many days from now. Whoever signed in before has to sign in
    /// again after more than a few minutes.</summary>
    protected void MoveTo(int days, int hour)
    {
        DateTimeOffset now = InRiyadh;
        Factory.Clock.Advance(new DateTimeOffset(now.Date.AddDays(days).AddHours(hour), now.Offset) - now);
    }

    protected static string FileUrl(Guid file) => $"{Diagnosis}/medical-files/{file}";

    protected static async Task<HttpResponseMessage> OpenAsync(HttpClient client, Guid file)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(FileUrl(file)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response;
    }

    protected static async Task<JsonElement[]> OpeningsAsync(HttpClient client, Guid file) =>
        [.. (await SendAsync(client, HttpMethod.Get, $"{FileUrl(file)}/openings", null, HttpStatusCode.OK)).EnumerateArray()];

    protected static Task<JsonElement[]> AuditAsync(HttpClient client, string entity, Guid? id = null) =>
        ItemsAsync(client, $"/api/v1/audit?entity={entity}{(id is null ? string.Empty : $"&entityId={id}")}&pageSize=100");

    /// <summary>The answer is <c>validation.failed</c> and names exactly these fields.</summary>
    protected static async Task AssertInvalidAsync(Task<HttpResponseMessage> request, params string[] fields)
    {
        JsonElement refused = await ReadAsync(request, HttpStatusCode.BadRequest);
        Assert.Equal("validation.failed", Text(refused, "code"));
        Assert.Equal(fields.Order(StringComparer.Ordinal),
            refused.GetProperty("errors").EnumerateArray().Select(e => Text(e, "field")!).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>Makes the database refuse every new row of the table meanwhile.</summary>
    protected async Task WhileNoRowCanBeAddedAsync(string table, Func<Task> act, string schema = "diagnosis")
    {
        await Factory.ExecuteAsync($"alter table {schema}.{table} add constraint no_new_rows check (false) not valid");
        try
        {
            await act();
        }
        finally
        {
            await Factory.ExecuteAsync($"alter table {schema}.{table} drop constraint no_new_rows");
        }
    }

    protected static byte[] Workbook() => Package("xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");

    /// <summary>An Office file with nothing in it: the part that is its main one, and the type it states for it.</summary>
    protected static byte[] Package(string mainPart, string type) => Zip(
        ("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/><Override PartName="/{mainPart}" ContentType="{type}"/></Types>
            """),
        ("_rels/.rels", $"""
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="{mainPart}"/></Relationships>
            """),
        (mainPart, "<main/>"));

    protected static byte[] Zip(params (string Name, string Text)[] parts)
    {
        using MemoryStream file = new();
        using (ZipArchive zip = new(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in parts)
            {
                using Stream part = zip.CreateEntry(name).Open();
                part.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return file.ToArray();
    }

    protected static JsonElement[] Files(JsonElement record) => [.. record.GetProperty("files").EnumerateArray()];

    /// <summary>Two categories. Autism and ADHD are in the first, hearing loss is in the second; autism and hearing loss
    /// have sub-types of their own.</summary>
    private static async Task<MedicalCatalog> CreateCatalogAsync(HttpClient layla)
    {
        async Task<Guid> AddAsync(string list, object entry) => Id(await SendAsync(layla, HttpMethod.Post, $"{Catalog}/{list}", entry, HttpStatusCode.Created));

        Guid developmental = await AddAsync("medical-categories", new { code = "DEV", nameAr = "اضطرابات النمو", nameEn = "Developmental disorders" });
        Guid sensory = await AddAsync("medical-categories", new { code = "SENS", nameAr = "الإعاقات الحسية", nameEn = "Sensory impairments" });
        return new MedicalCatalog(
            developmental,
            await AddAsync("medical-diagnoses", new
            {
                code = "ASD", nameAr = "اضطراب طيف التوحد", nameEn = "Autism spectrum disorder", parentId = developmental,
                attributes = new { subtypes = new[] { new { code = "CLASSIC", nameAr = "التوحد التقليدي", nameEn = "Classic autism" } } },
            }),
            await AddAsync("medical-diagnoses", new { code = "ADHD", nameAr = "فرط الحركة وتشتت الانتباه", nameEn = "ADHD", parentId = developmental }),
            sensory,
            await AddAsync("medical-diagnoses", new
            {
                code = "HEARING", nameAr = "ضعف السمع", nameEn = "Hearing loss", parentId = sensory,
                attributes = new { subtypes = new[] { new { code = "CONDUCTIVE", nameAr = "توصيلي", nameEn = "Conductive" } } },
            }));
    }
}

/// <summary>Everyone signed in, the student in Riyadh, and the catalog. Dispose it to close the clients.</summary>
internal sealed record DiagnosisWorld(
    HttpClient Ahmed, HttpClient Huda, HttpClient Omar, HttpClient Layla, Guid Student, MedicalCatalog Catalog) : IDisposable
{
    public void Dispose()
    {
        foreach (HttpClient client in new[] { Ahmed, Huda, Omar, Layla })
        {
            client.Dispose();
        }
    }
}

internal sealed record MedicalCatalog(Guid Developmental, Guid Autism, Guid Adhd, Guid Sensory, Guid HearingLoss);
