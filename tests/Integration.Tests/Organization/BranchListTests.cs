using System.Net;
using System.Text.Json;

namespace Integration.Tests.Organization;

/// <summary>O0: the seeded demo branches, the scope-filtered list, and X-Branch-Id validation.</summary>
[Collection(ApiCollection.Name)]
public sealed class BranchListTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PlatformAdministrator_SeesEveryBranch()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();

        JsonElement page = await (await admin.GetAsync(TestApi.Url("/api/v1/organization/branches"))).ReadAsync<JsonElement>();

        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(["DMM", "JED", "RUH"], page.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task UnknownBranchHeader_Is403()
    {
        using HttpClient admin = await factory.SignInAsync(ApiFactory.AdminEmail, ApiFactory.AdminPassword, Guid.NewGuid());

        HttpResponseMessage response = await admin.GetAsync(TestApi.Url("/api/v1/identity/me"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("identity.scope.branch_not_accessible", await response.CodeAsync());
    }

    [Fact]
    public async Task SeedingTwice_KeepsThreeBranches_AndNoCompany()
    {
        await factory.SeedAsync();

        Assert.Equal(0L, await factory.ScalarAsync<long>(
            "select count(*) from information_schema.tables where table_schema = 'organization' and table_name = 'companies'"));
        Assert.Equal(3L, await factory.ScalarAsync<long>("select count(*) from organization.branches"));
    }
}
