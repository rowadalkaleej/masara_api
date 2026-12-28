using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Identity;

/// <summary>B2: permission catalog, system roles, role administration (BR-IAM-003, BR-IAM-004, AC-004).</summary>
[Collection(ApiCollection.Name)]
public sealed class RoleTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Roles = "/api/v1/identity/roles";
    private static readonly string[] NewPermissions = ["identity.users.create", "organization.branches.view"];
    private static readonly string[] CuratorPermissions = ["identity.roles.view", "identity.roles.manage"];

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    [Trait("Category", "Lists")]
    public async Task Catalog_GroupsEveryModulesPermissions()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();

        JsonElement catalog = await (await admin.GetAsync(TestApi.Url("/api/v1/identity/permissions"))).ReadAsync<JsonElement>();

        string[] modules = [.. catalog.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("module").GetString()!)];
        Assert.Equal(["audit", "catalog", "configuration", "diagnosis", "education", "identity", "iep", "notifications", "organization", "students"], modules.Order());
        string[] codes = [.. catalog.GetProperty("modules").EnumerateArray()
            .SelectMany(m => m.GetProperty("groups").EnumerateArray())
            .SelectMany(g => g.GetProperty("permissions").EnumerateArray())
            .Select(p => p.GetProperty("code").GetString()!)];
        Assert.Contains("identity.roles.manage", codes);
        Assert.Contains("configuration.settings.update_global", codes);
    }

    [Fact]
    [Trait("Category", "Lists")]
    public async Task TenSystemRoles_AreSeeded_AndSeedingTwiceChangesNothing()
    {
        long roles = await factory.ScalarAsync<long>("select count(*) from identity.roles");
        long permissions = await factory.ScalarAsync<long>("select count(*) from identity.role_permissions");

        await factory.SeedAsync();

        Assert.Equal(10L, roles);
        Assert.Equal(roles, await factory.ScalarAsync<long>("select count(*) from identity.roles"));
        Assert.Equal(permissions, await factory.ScalarAsync<long>("select count(*) from identity.role_permissions"));
        // The administrator's platform assignment and the six demo assignments.
        Assert.Equal(7L, await factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments"));
    }

    [Fact]
    public async Task ExistingSystemRole_GainsDefaultsAddedLater_ButNotOnesAnAdministratorRemoved()
    {
        Guid teacher = await factory.RoleIdAsync("teacher");
        // A database from before a release that added "catalog.view" to the Teacher's defaults: the role
        // never held it and the seeder never granted it.
        await factory.ExecuteAsync(
            "delete from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = 'catalog.view'", ("r", teacher));
        await factory.ExecuteAsync(
            "delete from identity.system_role_default_grants where \"RoleId\" = @r and \"PermissionCode\" = 'catalog.view'", ("r", teacher));
        // An administrator removed another default, which was granted before.
        await factory.ExecuteAsync(
            "delete from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = 'education.groups.view'", ("r", teacher));

        await factory.SeedAsync();

        const string Holds = "select count(*) from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = @c";
        Assert.Equal(1L, await factory.ScalarAsync<long>(Holds, ("r", teacher), ("c", "catalog.view")));
        Assert.Equal(0L, await factory.ScalarAsync<long>(Holds, ("r", teacher), ("c", "education.groups.view")));
    }

    [Theory]
    [InlineData("platform_admin", "catalog.special_education.manage")]
    [InlineData("company_admin", "catalog.special_education.manage")]
    [InlineData("platform_admin", "diagnosis.referrals.send")]
    [InlineData("company_admin", "diagnosis.referrals.send")]
    [InlineData("platform_admin", "iep.rooms.manage")]
    [InlineData("company_admin", "iep.rooms.manage")]
    [InlineData("platform_admin", "iep.class_schedules.manage")]
    [InlineData("company_admin", "iep.class_schedules.manage")]
    public async Task AdministratorRole_GainsNewPermissions_LosesWhatIsWithheldFromAdministrators_AndTheHeadSupervisorKeepsIt(string key, string code)
    {
        Guid role = await factory.RoleIdAsync(key);
        // A database seeded while the administrators still held it, and that lacks a permission a release added.
        await factory.ExecuteAsync(
            "insert into identity.role_permissions (\"RoleId\", \"PermissionCode\") values (@r, @c)", ("r", role), ("c", code));
        await factory.ExecuteAsync(
            "delete from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = 'catalog.view'", ("r", role));

        await factory.SeedAsync();

        const string Holds = "select count(*) from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = @c";
        Assert.Equal(0L, await factory.ScalarAsync<long>(Holds, ("r", role), ("c", code)));
        Assert.Equal(1L, await factory.ScalarAsync<long>(Holds, ("r", role), ("c", "catalog.view")));
        Guid head = await factory.RoleIdAsync("special_education_supervisor");
        Assert.Equal(1L, await factory.ScalarAsync<long>(Holds, ("r", head), ("c", code)));
    }

    /// <summary>The Platform Administrator appoints the first Organization Administrator, but does not get what only that one may do.</summary>
    [Fact]
    public async Task WhatOnlyTheOrganizationAdministratorMayDo_IsNotTakenByThePlatformAdministrator()
    {
        const string Decide = "students.erasure.decide";
        const string Holds = "select count(*) from identity.role_permissions where \"RoleId\" = @r and \"PermissionCode\" = @c";
        const string Exceeds = "identity.delegation.exceeds_scope";
        Guid platform = await factory.RoleIdAsync("platform_admin");
        Guid organization = await factory.RoleIdAsync("company_admin");
        // As an older release left it.
        await factory.ExecuteAsync("insert into identity.role_permissions (\"RoleId\", \"PermissionCode\") values (@r, @c)", ("r", platform), ("c", Decide));
        await factory.SeedAsync();
        Assert.Equal(0L, await factory.ScalarAsync<long>(Holds, ("r", platform), ("c", Decide)));
        Assert.Equal(1L, await factory.ScalarAsync<long>(Holds, ("r", organization), ("c", Decide)));

        using HttpClient admin = await factory.SignInAsAdminAsync();
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        foreach (HttpClient client in new[] { admin, ahmed })
        {
            Assert.Equal(Exceeds, await (await CreateAsync(client, "Eraser", "platform", [Decide])).CodeAsync());
        }

        // The role editor reads it here, to not offer it.
        JsonElement catalog = await (await ahmed.GetAsync(TestApi.Url("/api/v1/identity/permissions"))).ReadAsync<JsonElement>();
        Assert.Equal([Decide], catalog.GetProperty("modules").EnumerateArray()
            .SelectMany(m => m.GetProperty("groups").EnumerateArray()).SelectMany(g => g.GetProperty("permissions").EnumerateArray())
            .Where(p => p.GetProperty("isOrganizationAdministratorOnly").GetBoolean()).Select(p => p.GetProperty("code").GetString()));

        Assert.Equal(Exceeds, await (await AssignAsync(ApiFactory.AdminEmail)).CodeAsync());
        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ApiFactory.Mohamed)).StatusCode);

        async Task<HttpResponseMessage> AssignAsync(string email) =>
            await admin.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{await factory.UserIdAsync(email)}/access"), new { roleId = organization });
    }

    [Fact]
    public async Task OrganizationAdministrator_IsAPlatformRole_ThatEditsGlobalSettings()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();
        Guid organizationAdmin = await factory.RoleIdAsync("company_admin");

        JsonElement role = await (await admin.GetAsync(TestApi.Url($"{Roles}/{organizationAdmin}"))).ReadAsync<JsonElement>();

        string[] codes = [.. role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];
        Assert.Equal("platform", role.GetProperty("level").GetString());
        Assert.Equal("Organization Administrator", role.GetProperty("nameEn").GetString());
        Assert.Contains("identity.roles.manage", codes);
        Assert.Contains("configuration.settings.update_global", codes);
        Assert.Contains("education.structure.manage", codes);
    }

    [Fact]
    public async Task CreateRole_ThenDuplicateName_Is409()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();

        HttpResponseMessage created = await CreateAsync(admin, "Therapist", "branch", ["identity.users.view"]);
        HttpResponseMessage duplicate = await CreateAsync(admin, " therapist ", "platform", []);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement body = await created.ReadAsync<JsonElement>();
        Assert.Equal("branch", body.GetProperty("level").GetString());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("identity.roles.name_taken", await duplicate.CodeAsync());
        Assert.Equal(1L, await factory.ScalarAsync<long>("select count(*) from identity.security_events where \"Type\" = 'RoleCreated'"));
    }

    [Fact]
    public async Task BranchRole_CannotHoldAPlatformLevelPermission_NorAnUnknownOne()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();

        HttpResponseMessage level = await CreateAsync(admin, "Too much", "branch", ["identity.roles.manage"]);
        HttpResponseMessage unknown = await CreateAsync(admin, "Typo", "branch", ["identity.users.veiw"]);
        HttpResponseMessage company = await CreateAsync(admin, "Company-ish", "company", []);

        Assert.Equal("identity.roles.permission_level", await level.CodeAsync());
        Assert.Equal("identity.roles.permission_unknown", await unknown.CodeAsync());
        Assert.Equal(HttpStatusCode.BadRequest, company.StatusCode);
    }

    [Fact]
    public async Task ReplacingPermissions_IsRecorded_InAuditLog_SecurityEvents_AndRoleHistory()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();
        JsonElement role = await (await CreateAsync(admin, "Coordinator", "branch", ["identity.users.view"])).ReadAsync<JsonElement>();
        string id = role.GetProperty("id").GetString()!;

        HttpResponseMessage replaced = await admin.PutAsJsonAsync(
            TestApi.Url($"{Roles}/{id}/permissions"),
            new { permissions = NewPermissions });

        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        JsonElement after = await replaced.ReadAsync<JsonElement>();
        Assert.Equal(["identity.users.create", "organization.branches.view"],
            after.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        Assert.NotEqual(role.GetProperty("version").GetUInt32(), after.GetProperty("version").GetUInt32());

        // One Create per initial code, then one Delete and two Creates.
        Assert.Equal(1L, await factory.ScalarAsync<long>(
            "select count(*) from shared.audit_logs where entity_name = 'RolePermission' and action = 3"));
        string details = await factory.ScalarAsync<string>(
            "select \"Details\"::text from identity.security_events where \"Type\" = 'RolePermissionsChanged'");
        Assert.Contains("identity.users.view", details, StringComparison.Ordinal);

        JsonElement history = await (await admin.GetAsync(TestApi.Url($"{Roles}/{id}/history"))).ReadAsync<JsonElement>();
        Assert.True(history.GetProperty("totalCount").GetInt32() >= 5);
    }

    [Fact]
    public async Task StaleVersion_Is409()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();
        JsonElement role = await (await CreateAsync(admin, "Nurse", "branch", [])).ReadAsync<JsonElement>();
        string id = role.GetProperty("id").GetString()!;
        uint version = role.GetProperty("version").GetUInt32();

        HttpResponseMessage first = await PutWithVersionAsync(admin, id, version, "School Nurse");
        HttpResponseMessage second = await PutWithVersionAsync(admin, id, version, "Nurse 2");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotNull(first.Headers.ETag);
        Assert.Equal("common.concurrency_conflict", await second.CodeAsync());
    }

    [Fact]
    public async Task Deactivating_KeepsTheRole_AndSystemRolesAreProtected()
    {
        using HttpClient admin = await factory.SignInAsAdminAsync();
        JsonElement role = await (await CreateAsync(admin, "Driver", "branch", [])).ReadAsync<JsonElement>();
        string id = role.GetProperty("id").GetString()!;
        Guid organizationAdmin = await factory.RoleIdAsync("company_admin");
        Guid platformAdmin = await factory.RoleIdAsync("platform_admin");

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(TestApi.Url($"{Roles}/{id}/deactivate"), null)).StatusCode);
        JsonElement inactive = await (await admin.GetAsync(TestApi.Url($"{Roles}?status=inactive"))).ReadAsync<JsonElement>();
        Assert.Equal(id, Assert.Single(inactive.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());

        HttpResponseMessage protectedRole = await admin.PostAsync(TestApi.Url($"{Roles}/{organizationAdmin}/deactivate"), null);
        Assert.Equal("identity.roles.cannot_deactivate", await protectedRole.CodeAsync());
        HttpResponseMessage locked = await admin.PutAsJsonAsync(TestApi.Url($"{Roles}/{platformAdmin}/permissions"), new { permissions = Array.Empty<string>() });
        Assert.Equal("identity.roles.system_locked", await locked.CodeAsync());
        HttpResponseMessage organizationLocked = await admin.PutAsJsonAsync(TestApi.Url($"{Roles}/{organizationAdmin}/permissions"), new { permissions = Array.Empty<string>() });
        Assert.Equal("identity.roles.system_locked", await organizationLocked.CodeAsync());
        HttpResponseMessage rename = await admin.PutAsJsonAsync(TestApi.Url($"{Roles}/{organizationAdmin}"), new { nameAr = "س", nameEn = "Boss" });
        Assert.Equal("identity.roles.system_locked", await rename.CodeAsync());
    }

    [Fact]
    public async Task RolePermissions_AreLimitedToWhatTheEditorHoldsOrganizationWide_NotInTheirBranch()
    {
        // Sara manages roles organization-wide, and holds "create users" only as Riyadh's branch manager.
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        string curator = (await (await CreateAsync(ahmed, "Role curator", "platform", CuratorPermissions)).ReadAsync<JsonElement>())
            .GetProperty("id").GetString()!;
        Guid saraId = await factory.UserIdAsync(ApiFactory.Sara);
        HttpResponseMessage assigned = await ahmed.PostAsJsonAsync(
            TestApi.Url($"/api/v1/identity/users/{saraId}/access"), new { roleId = curator });
        Assert.Equal(HttpStatusCode.Created, assigned.StatusCode);

        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, await factory.BranchIdAsync("RUH"));
        HttpResponseMessage beyond = await CreateAsync(sara, "Enroller", "branch", ["identity.users.create"]);
        HttpResponseMessage within = await CreateAsync(sara, "Viewer", "branch", ["identity.roles.view"]);

        Assert.Equal(HttpStatusCode.Forbidden, beyond.StatusCode);
        Assert.Equal("identity.delegation.exceeds_scope", await beyond.CodeAsync());
        Assert.Equal(HttpStatusCode.Created, within.StatusCode);
    }

    [Fact]
    public async Task CreatingTheSameRoleTwiceAtOnce_GivesOneRoleAndConflicts()
    {
        using HttpClient admin = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        HttpResponseMessage[] responses = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(_ => CreateAsync(admin, "Racer", "branch", [])));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(1L, await factory.ScalarAsync<long>("select count(*) from identity.roles where \"NameEn\" = 'Racer'"));
    }

    [Fact]
    public async Task ListingRoles_NeedsAuthentication()
    {
        using HttpClient anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TestApi.Url(Roles))).StatusCode);
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string nameEn, string level, string[] permissions) =>
        client.PostAsJsonAsync(TestApi.Url(Roles), new { nameAr = "دور " + nameEn, nameEn, level, permissions });

    private static Task<HttpResponseMessage> PutWithVersionAsync(HttpClient client, string id, uint version, string nameEn)
    {
        HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Roles}/{id}"))
        {
            Content = JsonContent.Create(new { nameAr = "ممرض", nameEn }),
        };
        request.Headers.IfMatch.Add(new System.Net.Http.Headers.EntityTagHeaderValue($"\"{version}\""));
        return client.SendAsync(request);
    }
}
