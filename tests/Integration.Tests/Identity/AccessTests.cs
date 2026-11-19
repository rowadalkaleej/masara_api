using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Identity;

/// <summary>
/// B3 with the BRD fixture (§4.5): Ahmed is company administrator; Sara is branch manager in Riyadh and
/// teacher in Jeddah; Mohamed is specialist in Riyadh and Dammam. AC-005, AC-006, AC-007, BR-014, BR-015.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AccessTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly string[] BranchesViewOnly = ["organization.branches.view"];

    private Guid riyadh;
    private Guid jeddah;
    private Guid dammam;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        riyadh = await factory.BranchIdAsync("RUH");
        jeddah = await factory.BranchIdAsync("JED");
        dammam = await factory.BranchIdAsync("DMM");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AC005_SarasTwoAssignments_ResolveDifferentlyPerBranch()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        Guid saraId = await UserIdAsync(ApiFactory.Sara);

        JsonElement access = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/users/{saraId}/access"))).ReadAsync<JsonElement>();
        Assert.Equal(["JED", "RUH"], access.GetProperty("branches").EnumerateArray().Select(b => b.GetProperty("code").GetString()));

        string[] inRiyadh = await PermissionsAsync(sara);
        sara.WorkIn(jeddah);
        string[] inJeddah = await PermissionsAsync(sara);

        Assert.Contains("identity.users.view", inRiyadh);
        Assert.DoesNotContain("identity.users.view", inJeddah);
        Assert.Contains("configuration.settings.view", inJeddah);
    }

    [Fact]
    public async Task AC006_SaraCannotWorkInDammam_NorSeeIt()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, dammam);

        HttpResponseMessage refused = await sara.GetAsync(TestApi.Url("/api/v1/identity/me/permissions"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.scope.branch_not_accessible", await refused.CodeAsync());

        sara.WorkIn(riyadh);
        JsonElement page = await (await sara.GetAsync(TestApi.Url("/api/v1/organization/branches"))).ReadAsync<JsonElement>();
        Assert.Equal(["JED", "RUH"], page.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("code").GetString()));

        // Ahmed has no branch assignment, so a branch manager cannot see him at all.
        Guid ahmedId = await UserIdAsync(ApiFactory.Ahmed);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"/api/v1/identity/users/{ahmedId}/access"))).StatusCode);
    }

    [Fact]
    public async Task AC007_MyBranches_AreRiyadhAndJeddah_WithRoleNames()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        JsonElement branches = await (await sara.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).ReadAsync<JsonElement>();

        Assert.Equal(["JED", "RUH"], branches.EnumerateArray().Select(b => b.GetProperty("code").GetString()));
        JsonElement ruh = branches.EnumerateArray().Single(b => b.GetProperty("code").GetString() == "RUH");
        Assert.Equal("Branch Manager", Assert.Single(ruh.GetProperty("roles").EnumerateArray()).GetProperty("nameEn").GetString());
    }

    [Fact]
    public async Task BR015_RemovingSarasRiyadhAssignment_AppliesOnHerNextRequest()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url("/api/v1/identity/me/permissions"))).StatusCode);
        Guid saraId = await UserIdAsync(ApiFactory.Sara);
        JsonElement access = await (await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/users/{saraId}/access"))).ReadAsync<JsonElement>();
        string assignmentId = access.GetProperty("branches").EnumerateArray()
            .Single(b => b.GetProperty("code").GetString() == "RUH")
            .GetProperty("assignments")[0].GetProperty("id").GetString()!;

        HttpResponseMessage removed = await ahmed.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{saraId}/access/{assignmentId}"));

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        HttpResponseMessage next = await sara.GetAsync(TestApi.Url("/api/v1/identity/me/permissions"));
        Assert.Equal("identity.scope.branch_not_accessible", await next.CodeAsync());
        Assert.Equal(1L, await factory.ScalarAsync<long>("select count(*) from identity.security_events where \"Type\" = 'RoleUnassigned'"));
    }

    [Fact]
    public async Task RolePermissionChange_AppliesOnTheNextRequest()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        Assert.Contains("identity.users.view", await PermissionsAsync(sara));
        Guid branchManager = await factory.RoleIdAsync("branch_manager");

        HttpResponseMessage replaced = await admin.PutAsJsonAsync(
            TestApi.Url($"/api/v1/identity/roles/{branchManager}/permissions"), new { permissions = BranchesViewOnly });

        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        Assert.DoesNotContain("identity.users.view", await PermissionsAsync(sara));
    }

    [Fact]
    public async Task BR014_SaraDelegatesOnlyWithinHerOwnScope()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        Guid mohamedId = await UserIdAsync(ApiFactory.Mohamed);
        Guid companyAdmin = await factory.RoleIdAsync("company_admin");
        Guid teacher = await factory.RoleIdAsync("teacher");

        HttpResponseMessage tooHigh = await AssignAsync(sara, mohamedId, companyAdmin, null);
        HttpResponseMessage otherBranch = await AssignAsync(sara, mohamedId, teacher, jeddah);
        HttpResponseMessage allowed = await AssignAsync(sara, mohamedId, teacher, riyadh);
        HttpResponseMessage again = await AssignAsync(sara, mohamedId, teacher, riyadh);

        Assert.Equal("identity.delegation.exceeds_scope", await tooHigh.CodeAsync());
        Assert.Equal("identity.delegation.exceeds_scope", await otherBranch.CodeAsync());
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        Assert.Equal("identity.access.already_assigned", await again.CodeAsync());
    }

    [Fact]
    public async Task BranchRole_NeedsABranch()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid mohamedId = await UserIdAsync(ApiFactory.Mohamed);

        HttpResponseMessage response = await AssignAsync(ahmed, mohamedId, await factory.RoleIdAsync("teacher"), null);

        Assert.Equal("identity.access.branch_required", await response.CodeAsync());
    }

    [Fact]
    public async Task TheLastPlatformAdministrator_CannotBeUnassigned()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();
        Guid adminId = await UserIdAsync(ApiFactory.AdminEmail);
        JsonElement access = await (await admin.GetAsync(TestApi.Url($"/api/v1/identity/users/{adminId}/access"))).ReadAsync<JsonElement>();
        string assignmentId = access.GetProperty("platform")[0].GetProperty("id").GetString()!;

        HttpResponseMessage response = await admin.DeleteAsync(TestApi.Url($"/api/v1/identity/users/{adminId}/access/{assignmentId}"));

        Assert.Equal("identity.access.last_platform_admin", await response.CodeAsync());
    }

    private static async Task<string[]> PermissionsAsync(HttpClient client)
    {
        JsonElement body = await (await client.GetAsync(TestApi.Url("/api/v1/identity/me/permissions"))).ReadAsync<JsonElement>();
        return [.. body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];
    }

    private static Task<HttpResponseMessage> AssignAsync(HttpClient client, Guid userId, Guid roleId, Guid? branchId) =>
        client.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{userId}/access"), new { roleId, branchId });

    private Task<Guid> UserIdAsync(string email) =>
        factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"NormalizedEmail\" = upper(@email)", ("email", email));
}
