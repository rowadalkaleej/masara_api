using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Organization;

/// <summary>O1: the company profile (BR-ORG-001, BR-ORG-004), public branding (D3) and status (D2).</summary>
[Collection(ApiCollection.Name)]
public sealed class CompanyTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Company = "/api/v1/organization/company";

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PublicProfile_NeedsNoSignIn_AndShowsNoContactDetails()
    {
        using HttpClient anonymous = factory.CreateClient();

        HttpResponseMessage response = await anonymous.GetAsync(TestApi.Url($"{Company}/public"));
        JsonElement company = await response.ReadAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("RAIS", company.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, company.GetProperty("logoVersion").ValueKind);
        Assert.False(company.TryGetProperty("email", out _));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url(Company))).StatusCode);
    }

    [Fact]
    public async Task CompanyAdministrator_UpdatesTheProfile_WithIfMatch_AndTheChangeIsAudited()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        HttpResponseMessage read = await ahmed.GetAsync(TestApi.Url(Company));
        string etag = read.Headers.ETag!.Tag;

        HttpResponseMessage updated = await PutAsync(ahmed, etag, "info@rais.example");
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("info@rais.example", (await updated.ReadAsync<JsonElement>()).GetProperty("email").GetString());
        Assert.NotEqual(etag, updated.Headers.ETag!.Tag);

        HttpResponseMessage stale = await PutAsync(ahmed, etag, "other@rais.example");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("common.concurrency_conflict", await stale.CodeAsync());

        string? audited = await factory.ScalarAsync<string?>(
            "select new_values->>'Email' from shared.audit_logs where entity_name = 'Company' and action = 2 order by timestamp desc limit 1");
        Assert.Equal("info@rais.example", audited);
    }

    [Fact]
    public async Task InvalidProfile_IsRejectedFieldByField()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        HttpResponseMessage response = await ahmed.PutAsJsonAsync(TestApi.Url(Company), new { nameAr = "", nameEn = "Rais", email = "not-an-email" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("nameAr", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("email", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BranchManager_CannotSeeOrEditTheCompanyProfile()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        Assert.Equal(HttpStatusCode.Forbidden, (await sara.GetAsync(TestApi.Url(Company))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PutAsJsonAsync(TestApi.Url(Company), new { nameAr = "x", nameEn = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.UploadAsync($"{Company}/logo", TestApi.Png)).StatusCode);
    }

    [Fact]
    public async Task Logo_IsUploaded_ServedToAnyone_Replaced_AndRemoved()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient anonymous = factory.CreateClient();

        Assert.Equal("organization.files.unsupported_type", await (await ahmed.UploadAsync($"{Company}/logo", "<svg/>"u8.ToArray())).CodeAsync());
        Assert.Equal("organization.files.too_large", await (await ahmed.UploadAsync($"{Company}/logo", [.. TestApi.Png, .. new byte[1024 * 1024]])).CodeAsync());

        HttpResponseMessage first = await ahmed.UploadAsync($"{Company}/logo", TestApi.Png);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        string firstKey = await LogoKeyAsync();
        string? version = (await first.ReadAsync<JsonElement>()).GetProperty("logoVersion").GetString();
        Assert.Equal(version, (await (await anonymous.GetAsync(TestApi.Url($"{Company}/public"))).ReadAsync<JsonElement>()).GetProperty("logoVersion").GetString());

        HttpResponseMessage image = await anonymous.GetAsync(TestApi.Url($"{Company}/logo"));
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TestApi.Png, await image.Content.ReadAsByteArrayAsync());
        Assert.Contains("public", image.Headers.CacheControl!.ToString(), StringComparison.Ordinal);

        using HttpRequestMessage conditional = new(HttpMethod.Get, TestApi.Url($"{Company}/logo"));
        conditional.Headers.IfNoneMatch.Add(image.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await anonymous.SendAsync(conditional)).StatusCode);

        HttpResponseMessage second = await ahmed.UploadAsync($"{Company}/logo", TestApi.Png);
        Assert.NotEqual(version, (await second.ReadAsync<JsonElement>()).GetProperty("logoVersion").GetString());
        Assert.False(File.Exists(StoredPath(firstKey)));
        Assert.True(File.Exists(StoredPath(await LogoKeyAsync())));

        string secondKey = await LogoKeyAsync();
        JsonElement removed = await (await ahmed.DeleteAsync(TestApi.Url($"{Company}/logo"))).ReadAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("logoVersion").ValueKind);
        Assert.False(File.Exists(StoredPath(secondKey)));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(TestApi.Url($"{Company}/logo"))).StatusCode);
    }

    [Fact]
    public async Task OnlyPlatformAdministrators_ChangeTheCompanyStatus()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient admin = await factory.SignInAsAdminAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await ahmed.PostAsJsonAsync(TestApi.Url($"{Company}/status"), new { isActive = false })).StatusCode);

        HttpResponseMessage changed = await admin.PostAsJsonAsync(TestApi.Url($"{Company}/status"), new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.False((await changed.ReadAsync<JsonElement>()).GetProperty("isActive").GetBoolean());

        // Display only (D2): the company's users keep working.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.GetAsync(TestApi.Url(Company))).StatusCode);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string etag, string email)
    {
        HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url(Company))
        {
            Content = JsonContent.Create(new { nameAr = "مدارس رواد الخليج", nameEn = "Rowad Alkhaleej Schools", email, phoneNumber = "0110000000" }),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(etag));
        return client.SendAsync(request);
    }

    private Task<string> LogoKeyAsync() =>
        factory.ScalarAsync<string>("select \"LogoKey\" from organization.companies limit 1");

    private static string StoredPath(string key) =>
        Path.Combine(Path.GetTempPath(), "masara-integration-files", key);
}
