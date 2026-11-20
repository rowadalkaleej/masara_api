using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Organization;

/// <summary>O2: create, edit, logo, list, activate and deactivate branches (BR-ORG-002, BR-008, BR-013, D4, D5).</summary>
[Collection(ApiCollection.Name)]
public sealed class BranchManagementTests(ApiFactory factory) : IAsyncLifetime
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
    public async Task Create_UpperCasesTheCode_AndRefusesBadOrTakenCodes()
    {
        using HttpClient ahmed = await AhmedAsync();

        HttpResponseMessage created = await CreateAsync(ahmed, " mkk-1 ");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement branch = await created.ReadAsync<JsonElement>();
        Assert.Equal("MKK-1", branch.GetProperty("code").GetString());
        Assert.True(branch.GetProperty("isActive").GetBoolean());
        Assert.Equal($"{Branches}/{branch.GetProperty("id").GetGuid()}", created.Headers.Location!.ToString());

        Assert.Equal("organization.branches.code_taken", await (await CreateAsync(ahmed, "MKK-1")).CodeAsync());
        HttpResponseMessage invalid = await CreateAsync(ahmed, "a b");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("organization.branches.code_invalid", await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(ahmed, "X")).StatusCode);

        Assert.Equal(1L, await factory.ScalarAsync<long>(
            "select count(*) from shared.outbox_messages where type like '%BranchCreated%'"));
    }

    [Fact]
    public async Task TwoCreatesWithTheSameCode_OneWinsAndTheOtherIs409()
    {
        using HttpClient ahmed = await AhmedAsync();

        HttpResponseMessage[] responses = await Task.WhenAll(CreateAsync(ahmed, "TWIN"), CreateAsync(ahmed, "TWIN"));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1L, await factory.ScalarAsync<long>("select count(*) from organization.branches where \"Code\" = 'TWIN'"));
    }

    [Fact]
    public async Task BranchManager_EditsTheirOwnBranch_ButNotOthers_AndCannotCreate()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);

        HttpResponseMessage read = await sara.GetAsync(TestApi.Url($"{Branches}/{riyadh}"));
        HttpResponseMessage updated = await UpdateAsync(sara, riyadh, read.Headers.ETag!.Tag, "Riyadh Main Branch");
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("RUH", (await updated.ReadAsync<JsonElement>()).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await UpdateAsync(sara, jeddah, "\"1\"", "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"{Branches}/{dammam}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(sara, "NEW")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sara.PostAsync(TestApi.Url($"{Branches}/{riyadh}/deactivate"), null)).StatusCode);
    }

    [Fact]
    public async Task Update_WithAStaleVersion_Is409_AndTheCodeNeverChanges()
    {
        using HttpClient ahmed = await AhmedAsync();
        string etag = (await ahmed.GetAsync(TestApi.Url($"{Branches}/{jeddah}"))).Headers.ETag!.Tag;

        Assert.Equal(HttpStatusCode.OK, (await UpdateAsync(ahmed, jeddah, etag, "Jeddah 1")).StatusCode);
        HttpResponseMessage stale = await UpdateAsync(ahmed, jeddah, etag, "Jeddah 2");

        Assert.Equal("common.concurrency_conflict", await stale.CodeAsync());
        Assert.Equal("JED", await factory.ScalarAsync<string>("select \"Code\" from organization.branches where \"Id\" = @id", ("id", jeddah)));
        Assert.Equal("Jeddah 1", await factory.ScalarAsync<string>(
            "select new_values->>'NameEn' from shared.audit_logs where entity_name = 'Branch' and entity_id = @id and action = 2",
            ("id", jeddah.ToString())));
    }

    [Fact]
    public async Task List_FiltersSortsAndPagesStably_AndListsCities()
    {
        using HttpClient ahmed = await AhmedAsync();
        await CreateAsync(ahmed, "RUH-2", city: "Riyadh");

        JsonElement inRiyadh = await (await ahmed.GetAsync(TestApi.Url($"{Branches}?city=Riyadh&sort=-code"))).ReadAsync<JsonElement>();
        Assert.Equal(["RUH-2", "RUH"], Codes(inRiyadh));

        JsonElement byCity = await (await ahmed.GetAsync(TestApi.Url($"{Branches}?sort=city"))).ReadAsync<JsonElement>();
        Assert.Equal(["DMM", "JED", "RUH", "RUH-2"], Codes(byCity));

        List<string> paged = [];
        for (int page = 1; page <= 4; page++)
        {
            paged.AddRange(Codes(await (await ahmed.GetAsync(TestApi.Url($"{Branches}?sort=city&page={page}&pageSize=1"))).ReadAsync<JsonElement>()));
        }

        Assert.Equal(Codes(byCity), paged);
        Assert.Equal(["Dammam", "Jeddah", "Riyadh"],
            (await (await ahmed.GetAsync(TestApi.Url($"{Branches}/cities"))).ReadAsync<JsonElement>()).EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task BranchLogo_IsStoredAndServed_OnlyToThoseWhoSeeTheBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, riyadh);

        JsonElement branch = await (await ahmed.UploadAsync($"{Branches}/{jeddah}/logo", TestApi.Png)).ReadAsync<JsonElement>();
        Assert.NotEqual(JsonValueKind.Null, branch.GetProperty("logoVersion").ValueKind);

        HttpResponseMessage image = await ahmed.GetAsync(TestApi.Url($"{Branches}/{jeddah}/logo"));
        Assert.Equal(TestApi.Png, await image.Content.ReadAsByteArrayAsync());
        Assert.Contains("private", image.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.GetAsync(TestApi.Url($"{Branches}/{jeddah}/logo"))).StatusCode);
    }

    [Fact]
    public async Task Deactivation_KeepsEverything_EndsSessionsOfUsersLeftWithNoBranch_AndReactivationRestores()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);
        long assignments = await factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments");

        // Mohamed still has Riyadh: his session survives Dammam's deactivation.
        await DeactivateAsync(ahmed, dammam);
        Assert.Equal(HttpStatusCode.OK, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);

        // Without Riyadh he has no branch left; Sara still has Jeddah.
        JsonElement deactivated = await DeactivateAsync(ahmed, riyadh);
        Assert.False(deactivated.GetProperty("isActive").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        Assert.Equal(1L, await factory.ScalarAsync<long>(
            "select count(*) from identity.user_sessions where \"RevokeReason\" = 'BranchAccessLost'"));

        // He can still sign in, and sees why the app is empty.
        using HttpClient again = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Assert.Empty((await (await again.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).ReadAsync<JsonElement>()).EnumerateArray());

        // Repeating the request changes nothing and raises no second event.
        await DeactivateAsync(ahmed, riyadh);
        Assert.Equal(2L, await factory.ScalarAsync<long>(
            "select count(*) from shared.outbox_messages where type like '%BranchDeactivated%'"));
        Assert.Equal(assignments, await factory.ScalarAsync<long>("select count(*) from identity.user_role_assignments"));

        // Administrators still see inactive branches; reactivation restores Mohamed's access.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.GetAsync(TestApi.Url($"{Branches}/{riyadh}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ahmed.PostAsync(TestApi.Url($"{Branches}/{riyadh}/activate"), null)).StatusCode);
        await factory.ProcessOutboxAsync();
        string[] codes = [.. (await (await again.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).ReadAsync<JsonElement>())
            .EnumerateArray().Select(b => b.GetProperty("code").GetString()!)];
        Assert.Equal(["RUH"], codes);
    }

    private Task<HttpClient> AhmedAsync() => factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

    private async Task<JsonElement> DeactivateAsync(HttpClient client, Guid branchId)
    {
        HttpResponseMessage response = await client.PostAsync(TestApi.Url($"{Branches}/{branchId}/deactivate"), null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await factory.ProcessOutboxAsync();
        return await response.ReadAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string code, string city = "Makkah") =>
        client.PostAsJsonAsync(TestApi.Url(Branches), new { code, nameAr = "فرع " + code, nameEn = code + " Branch", city });

    private static Task<HttpResponseMessage> UpdateAsync(HttpClient client, Guid branchId, string etag, string nameEn)
    {
        HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Branches}/{branchId}"))
        {
            Content = JsonContent.Create(new { nameAr = "فرع", nameEn, city = "Jeddah", email = "branch@rais.example" }),
        };
        request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag));
        return client.SendAsync(request);
    }

    private static string[] Codes(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("code").GetString()!)];
}
