using System.Text.Json;

namespace Integration.Tests.Organization;

/// <summary>O4: every Organization endpoint is in the OpenAPI document (one organization: no company routes).</summary>
[Collection(ApiCollection.Name)]
public sealed class OrganizationHardeningTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task OpenApi_ListsEveryOrganizationEndpoint()
    {
        using HttpClient client = factory.CreateClient();

        JsonElement document = await (await client.GetAsync(TestApi.Url("/openapi/v1.json"))).ReadAsync<JsonElement>();
        string[] paths = [.. document.GetProperty("paths").EnumerateObject().Select(p => p.Name)];

        foreach (string expected in new[]
        {
            "/api/v1/organization/branches", "/api/v1/organization/branches/cities",
            "/api/v1/organization/branches/{branchId}", "/api/v1/organization/branches/{branchId}/logo",
            "/api/v1/organization/branches/{branchId}/deactivate", "/api/v1/organization/branches/{branchId}/activate",
            "/api/v1/organization/branches/{branchId}/manager", "/api/v1/organization/branches/{branchId}/users",
            "/api/v1/organization/branches/{branchId}/history", "/api/v1/organization/overview",
        })
        {
            Assert.Contains(expected, paths);
        }

        Assert.DoesNotContain(paths, p => p.StartsWith("/api/v1/organization/company", StringComparison.Ordinal));
    }
}
