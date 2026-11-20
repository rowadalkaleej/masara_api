using System.Net.Http.Headers;
using System.Text.Json;

namespace Integration.Tests.Organization;

/// <summary>O4 security pass: the anonymous branding routes carry the hardening headers and the intended
/// caching, and every Organization endpoint is in the OpenAPI document.</summary>
[Collection(ApiCollection.Name)]
public sealed class OrganizationHardeningTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PublicBranding_CarriesHardeningHeaders_AndOnlyTheLogoIsCached()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        await ahmed.UploadAsync("/api/v1/organization/company/logo", TestApi.Png);
        using HttpClient anonymous = factory.CreateClient();

        HttpResponseMessage company = await anonymous.GetAsync(TestApi.Url("/api/v1/organization/company/public"));
        HttpResponseMessage logo = await anonymous.GetAsync(TestApi.Url("/api/v1/organization/company/logo"));

        foreach (HttpResponseMessage response in new[] { company, logo })
        {
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        }
        Assert.True(company.Headers.CacheControl?.NoCache);
        Assert.True(logo.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromSeconds(300), logo.Headers.CacheControl?.MaxAge);
        Assert.Equal(new MediaTypeHeaderValue("image/png"), logo.Content.Headers.ContentType);
    }

    [Fact]
    public async Task OpenApi_ListsEveryOrganizationEndpoint()
    {
        using HttpClient client = factory.CreateClient();

        JsonElement document = await (await client.GetAsync(TestApi.Url("/openapi/v1.json"))).ReadAsync<JsonElement>();
        string[] paths = [.. document.GetProperty("paths").EnumerateObject().Select(p => p.Name)];

        foreach (string expected in new[]
        {
            "/api/v1/organization/company", "/api/v1/organization/company/public", "/api/v1/organization/company/logo",
            "/api/v1/organization/company/status", "/api/v1/organization/branches", "/api/v1/organization/branches/cities",
            "/api/v1/organization/branches/{branchId}", "/api/v1/organization/branches/{branchId}/logo",
            "/api/v1/organization/branches/{branchId}/deactivate", "/api/v1/organization/branches/{branchId}/activate",
            "/api/v1/organization/branches/{branchId}/manager", "/api/v1/organization/branches/{branchId}/users",
            "/api/v1/organization/branches/{branchId}/history", "/api/v1/organization/overview",
        })
        {
            Assert.Contains(expected, paths);
        }
    }
}
