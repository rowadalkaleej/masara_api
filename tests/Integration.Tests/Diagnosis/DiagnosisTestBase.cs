using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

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
    protected const string Students = "/api/v1/students";
    protected const string Catalog = "/api/v1/catalog";
    protected const string Diagnosis = "/api/v1/diagnosis";
    protected const string SalemsIdNumber = "1800000001";

    /// <summary>The phone of the guardian Salem is registered with.</summary>
    protected const string SalemsPhone = "0580000001";

    internal async Task<DiagnosisWorld> WorldAsync()
    {
        HttpClient ahmed = await AhmedAsync();
        Guid salem = await RegisterAsync(ahmed, Riyadh, SalemsIdNumber);
        HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        return new DiagnosisWorld(
            ahmed, await StaffAsync(ahmed, "huda", Supervisor, Riyadh), await StaffAsync(ahmed, "omar", Supervisor, Jeddah), layla,
            salem, await CreateCatalogAsync(layla));
    }

    /// <summary>Creates a staff user with the role in the branch (none: organization-wide) and signs them in there.</summary>
    protected async Task<HttpClient> StaffAsync(HttpClient ahmed, string name, string role, Guid? branch = null)
    {
        await CreateUserAsync(ahmed, name, role, branch is { } id ? [id] : []);
        return await SignInNewUserAsync(name, branch);
    }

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

    protected static async Task AssertRefusedAsync(HttpStatusCode status, string code, Task<HttpResponseMessage> request)
    {
        HttpResponseMessage response = await request;
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Equal(code, JsonElement.Parse(text).GetProperty("code").GetString());
    }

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
