using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Organization;

/// <summary>O3: branch manager (BR-ORG-003, D1), branch staff, branch history (BR-ORG-004) and the overview.</summary>
[Collection(ApiCollection.Name)]
public sealed class BranchAdministrationTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Branches = "/api/v1/organization/branches";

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
    public async Task Manager_IsSetChangedAndCleared_WarnsWithoutARole_AndGrantsNothing()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid sara = await factory.UserIdAsync(ApiFactory.Sara);
        Guid mohamed = await factory.UserIdAsync(ApiFactory.Mohamed);
        long assignments = await factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments");
        await factory.SetNameEnAsync(ApiFactory.Mohamed, "Mohamed in English");

        JsonElement riyadhManaged = await (await SetManagerAsync(ahmed, riyadh, sara)).ReadAsync<JsonElement>();
        Assert.Equal(sara, riyadhManaged.GetProperty("manager").GetProperty("userId").GetGuid());
        Assert.True(riyadhManaged.GetProperty("manager").GetProperty("hasManagerRole").GetBoolean());

        // Sara teaches in Jeddah: a role there, but not Branch Manager, so the screen still warns.
        JsonElement saraInJeddah = await (await SetManagerAsync(ahmed, jeddah, sara)).ReadAsync<JsonElement>();
        Assert.False(saraInJeddah.GetProperty("manager").GetProperty("hasManagerRole").GetBoolean());

        // Mohamed holds no role in Jeddah: allowed, flagged, and no role appears (decision D1).
        JsonElement jeddahManaged = await (await SetManagerAsync(ahmed, jeddah, mohamed)).ReadAsync<JsonElement>();
        Assert.False(jeddahManaged.GetProperty("manager").GetProperty("hasManagerRole").GetBoolean());
        Assert.Equal("Mohamed in English", jeddahManaged.GetProperty("manager").GetProperty("fullNameEn").GetString());
        Assert.Equal(assignments, await factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments"));

        JsonElement list = await (await ahmed.GetAsync(TestApi.Url($"{Branches}?sort=code"))).ReadAsync<JsonElement>();
        JsonElement overview = await (await ahmed.GetAsync(TestApi.Url("/api/v1/organization/overview"))).ReadAsync<JsonElement>();
        foreach (JsonElement row in new[] { list.GetProperty("items")[1], overview.GetProperty("branches").EnumerateArray().Single(b => b.GetProperty("code").GetString() == "JED") })
        {
            Assert.Equal(("Mohamed Al-Otaibi", "Mohamed in English"), (row.GetProperty("managerName").GetString(), row.GetProperty("managerNameEn").GetString()));
        }

        HttpResponseMessage cleared = await SetManagerAsync(ahmed, jeddah, null);
        Assert.Equal(JsonValueKind.Null, (await cleared.ReadAsync<JsonElement>()).GetProperty("manager").ValueKind);

        // Riyadh set; Jeddah set to Sara, changed to Mohamed, then cleared.
        Assert.Equal(4L, await factory.ScalarAsync<long>(
            "select count(*) from shared.outbox_messages where type like '%BranchManagerChanged%'"));
        Assert.Equal(mohamed.ToString(), await factory.ScalarAsync<string>(
            "select old_values->>'ManagerUserId' from shared.audit_logs where entity_name = 'Branch' and entity_id = @id order by timestamp desc limit 1",
            ("id", jeddah.ToString())));
    }

    [Fact]
    public async Task Manager_MustBeAnActiveUser_AndOnlyBranchManagersMaySetIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        Guid mohamed = await factory.UserIdAsync(ApiFactory.Mohamed);

        Assert.Equal("organization.branches.manager_invalid", await (await SetManagerAsync(ahmed, riyadh, Guid.NewGuid())).CodeAsync());
        await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{mohamed}/deactivate"), null);
        Assert.Equal("organization.branches.manager_invalid", await (await SetManagerAsync(ahmed, riyadh, mohamed)).CodeAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await SetManagerAsync(sara, riyadh, null)).StatusCode);
    }

    [Fact]
    public async Task Manager_WithAStaleVersion_Is409()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid sara = await factory.UserIdAsync(ApiFactory.Sara);
        string etag = (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}"))).Headers.ETag!.Tag;

        Assert.Equal(HttpStatusCode.OK, (await SetManagerAsync(ahmed, riyadh, sara, etag)).StatusCode);
        Assert.Equal("common.concurrency_conflict", await (await SetManagerAsync(ahmed, riyadh, null, etag)).CodeAsync());
    }

    [Fact]
    public async Task BranchUsers_ListThatBranchsStaffWithTheirRoles_AndAreSearchable()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);

        JsonElement staff = await (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}/users"))).ReadAsync<JsonElement>();
        string[] emails = [.. staff.GetProperty("items").EnumerateArray().Select(u => u.GetProperty("email").GetString()!)];
        Assert.Contains(ApiFactory.Sara, emails);
        Assert.Contains(ApiFactory.Mohamed, emails);
        Assert.DoesNotContain(ApiFactory.Ahmed, emails);
        Assert.All(staff.GetProperty("items").EnumerateArray(), u => Assert.NotEmpty(u.GetProperty("roles").EnumerateArray()));

        JsonElement found = await (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}/users?search=sara%40demo"))).ReadAsync<JsonElement>();
        Assert.Equal(ApiFactory.Sara, Assert.Single(found.GetProperty("items").EnumerateArray()).GetProperty("email").GetString());

        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"{Branches}/{riyadh}/users"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Branches}/{dammam}/users"))).StatusCode);
    }

    /// <summary>Who has no English name stands where the name that is shown belongs.</summary>
    [Fact]
    public async Task BranchUsers_AreFoundAndSortedByTheirEnglishNamesToo()
    {
        using HttpClient ahmed = await AhmedAsync();
        await factory.SetNameEnAsync(ApiFactory.Sara, "Aaa in English");
        string[] mohamed = ["Mohamed Al-Otaibi", "-"];
        string sara = await factory.ScalarAsync<string>("select \"FullName\" from identity.users where \"Email\" = @e", ("e", ApiFactory.Sara));

        Assert.Equal([[sara, "Aaa in English"]], await NamesAsync("?search=in%20engl"));
        string[][] inEnglish = await NamesAsync("?sort=nameEn");
        Assert.Equal([sara, "Aaa in English"], inEnglish[0]);
        Assert.Contains(mohamed, inEnglish);
        string[] byName = [.. (await NamesAsync(string.Empty)).Select(n => n[0])];

        await factory.SetNameEnAsync(ApiFactory.Sara, "Zzz in English");
        Assert.Equal([sara, "Zzz in English"], (await NamesAsync("?sort=nameEn"))[^1]);
        Assert.Equal(byName, (await NamesAsync("?sort=name")).Select(n => n[0]));
        Assert.Equal(byName.Length, inEnglish.Length);
        Assert.Equal(Enumerable.Reverse(byName), (await NamesAsync("?sort=-name")).Select(n => n[0]));
        Assert.Equal([sara, "Zzz in English"], (await NamesAsync("?sort=-NameEn"))[0]);
        // Page by page, where the order of two people with one name must not change between the pages.
        await factory.ExecuteAsync("update identity.users set \"FullName\" = 'Same', \"FullNameEn\" = null");
        foreach (string sort in new[] { "name", "-name", "nameEn", "-nameEn" })
        {
            List<string> paged = [];
            for (int page = 1; page <= byName.Length; page++)
            {
                JsonElement one = await (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}/users?sort={sort}&page={page}&pageSize=1"))).ReadAsync<JsonElement>();
                paged.Add(one.GetProperty("items")[0].GetProperty("email").GetString()!);
            }

            Assert.Equal(byName.Length, paged.Distinct().Count());
        }

        async Task<string[][]> NamesAsync(string query) =>
        [
            .. (await (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}/users{query}"))).ReadAsync<JsonElement>()).GetProperty("items").EnumerateArray()
                .Select(u => new[] { u.GetProperty("fullName").GetString()!, u.GetProperty("fullNameEn").GetString() ?? "-" }),
        ];
    }

    [Fact]
    public async Task History_ShowsOnlyThatBranchsChanges_NewestFirst()
    {
        using HttpClient ahmed = await AhmedAsync();
        await UpdateNameAsync(ahmed, riyadh, "Riyadh 1");
        await UpdateNameAsync(ahmed, riyadh, "Riyadh 2");
        await UpdateNameAsync(ahmed, jeddah, "Jeddah 1");

        JsonElement history = await (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}/history"))).ReadAsync<JsonElement>();
        JsonElement[] rows = [.. history.GetProperty("items").EnumerateArray()];

        Assert.All(rows, r => Assert.Equal(riyadh.ToString(), r.GetProperty("entityId").GetString()));
        Assert.Equal("Riyadh 2", rows[0].GetProperty("newValues").GetProperty("NameEn").GetString());
        Assert.Equal("Riyadh 1", rows[1].GetProperty("newValues").GetProperty("NameEn").GetString());
    }

    [Fact]
    public async Task Overview_CountsBranchesAndStaff_ForOrganizationWideUsersOnly()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        await ahmed.PostAsync(TestApi.Url($"{Branches}/{dammam}/deactivate"), null);
        JsonElement before = await (await ahmed.GetAsync(TestApi.Url("/api/v1/organization/overview"))).ReadAsync<JsonElement>();

        // A deactivated user no longer counts as staff, in the total or in their branches.
        Guid mohamed = await factory.UserIdAsync(ApiFactory.Mohamed);
        await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{mohamed}/deactivate"), null);

        JsonElement overview = await (await ahmed.GetAsync(TestApi.Url("/api/v1/organization/overview"))).ReadAsync<JsonElement>();

        Assert.Equal(3, overview.GetProperty("branchCount").GetInt32());
        Assert.Equal(2, overview.GetProperty("activeBranchCount").GetInt32());
        Assert.Equal(before.GetProperty("userCount").GetInt32() - 1, overview.GetProperty("userCount").GetInt32());
        static int Ruh(JsonElement o) => o.GetProperty("branches").EnumerateArray()
            .Single(b => b.GetProperty("code").GetString() == "RUH").GetProperty("userCount").GetInt32();
        Assert.Equal(Ruh(before) - 1, Ruh(overview));

        HttpResponseMessage denied = await sara.GetAsync(TestApi.Url("/api/v1/organization/overview"));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("organization.overview.organization_wide_only", await denied.CodeAsync());
    }

    private Task<HttpClient> AhmedAsync() => factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

    private static Task<HttpResponseMessage> SetManagerAsync(HttpClient client, Guid branchId, Guid? userId, string? etag = null)
    {
        HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Branches}/{branchId}/manager"))
        {
            Content = JsonContent.Create(new { userId }),
        };
        if (etag is not null)
        {
            request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag));
        }

        return client.SendAsync(request);
    }

    private static async Task UpdateNameAsync(HttpClient client, Guid branchId, string nameEn)
    {
        HttpResponseMessage response = await client.PutAsJsonAsync(
            TestApi.Url($"{Branches}/{branchId}"), new { nameAr = "فرع", nameEn, city = "City" });
        response.EnsureSuccessStatusCode();
    }
}
