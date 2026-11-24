using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Configuration;

/// <summary>C2: editing at Global, Company and Branch (BR-CFG-002…007, BR-009…011), every refusal in the rules'
/// order, concurrency, cache invalidation and the Identity policies reading the company's values.</summary>
[Collection(ApiCollection.Name)]
public sealed class SettingsEditTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Api = "/api/v1/configuration/settings";
    private const string Language = "localization.defaultLanguage";

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task TheBrdExample_GlobalEnglish_CompanyArabic_RiyadhInherits_JeddahOverrides_AndRemovingItRestoresArabic()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        Guid jeddah = await factory.BranchIdAsync("JED");
        using HttpClient admin = await factory.SignInAsAdminAsync();
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, $"{Api}/{Language}/global", "en")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"{Api}/{Language}/company", "ar")).StatusCode);
        HttpResponseMessage jeddahSet = await PutAsync(ahmed, $"{Api}/{Language}/branches/{jeddah}", "en");
        Assert.Equal(HttpStatusCode.OK, jeddahSet.StatusCode);
        JsonElement jeddahRow = await jeddahSet.ReadAsync<JsonElement>();
        Assert.Equal("branch", jeddahRow.GetProperty("source").GetString());
        Assert.Equal("ar", jeddahRow.GetProperty("inheritedValue").GetString());

        Assert.Equal("ar", await EffectiveAsync(ahmed, riyadh));
        Assert.Equal("en", await EffectiveAsync(ahmed, jeddah));

        HttpResponseMessage removed = await ahmed.DeleteAsync(TestApi.Url($"{Api}/{Language}/branches/{jeddah}"));
        JsonElement restored = await removed.ReadAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal("ar", restored.GetProperty("value").GetString());
        Assert.Equal("company", restored.GetProperty("source").GetString());
        Assert.False(restored.GetProperty("isOverridden").GetBoolean());
        Assert.Equal("ar", await EffectiveAsync(ahmed, jeddah));

        // Removing a missing override is a no-op.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/{Language}/branches/{jeddah}"))).StatusCode);
        long events = await factory.ScalarAsync<long>("select count(*) from shared.outbox_messages where type like '%SettingChanged%'");
        Assert.Equal(4, events);
    }

    [Fact]
    public async Task EveryRefusal_HasItsOwnCode()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid riyadh = await factory.BranchIdAsync("RUH");

        await AssertRefusedAsync(await PutAsync(ahmed, $"{Api}/general.unknown/company", 1), HttpStatusCode.NotFound, "configuration.settings.not_found");
        await AssertRefusedAsync(await PutAsync(ahmed, $"{Api}/security.session.accessTokenMinutes/company", 30),
            HttpStatusCode.Conflict, "configuration.settings.not_overridable");
        await AssertRefusedAsync(await PutAsync(ahmed, $"{Api}/{TestSettings.Restricted}/branches/{riyadh}", true),
            HttpStatusCode.Forbidden, "configuration.settings.restricted");
        await AssertRefusedAsync(await PutAsync(ahmed, $"{Api}/{Language}/company", "fr"), HttpStatusCode.BadRequest, "configuration.value.not_allowed");
        await AssertRefusedAsync(await PutAsync(ahmed, $"{Api}/{Language}/company", 5), HttpStatusCode.BadRequest, "configuration.value.invalid_type");

        HttpResponseMessage range = await PutAsync(ahmed, $"{Api}/security.password.minLength/company", 6);
        await AssertRefusedAsync(range, HttpStatusCode.BadRequest, "configuration.value.out_of_range");
        var problem = JsonElement.Parse(await range.Content.ReadAsStringAsync());
        Assert.Equal(8, problem.GetProperty("min").GetInt32());
        Assert.Equal(128, problem.GetProperty("max").GetInt32());

        Assert.Equal(0L, await factory.ScalarAsync<long>("select count(*) from configuration.setting_values"));
    }

    [Fact]
    public async Task BranchOverrides_NeedTheRightInThatBranch()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        Guid jeddah = await factory.BranchIdAsync("JED");
        Guid dammam = await factory.BranchIdAsync("DMM");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, riyadh);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(sara, $"{Api}/{Language}/branches/{riyadh}", "en")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(sara, $"{Api}/{Language}/branches/{jeddah}", "en")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(sara, $"{Api}/{Language}/branches/{dammam}", "en")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(sara, $"{Api}/{Language}/company", "en")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(mohamed, $"{Api}/{Language}/branches/{riyadh}", "ar")).StatusCode);
    }

    [Fact]
    public async Task AStaleIfMatch_IsAConflict()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        HttpResponseMessage first = await PutAsync(ahmed, $"{Api}/{Language}/company", "en", "\"0\"");
        string etag = first.Headers.ETag!.Tag;
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"{Api}/{Language}/company", "ar", etag)).StatusCode);
        HttpResponseMessage stale = await PutAsync(ahmed, $"{Api}/{Language}/company", "en", etag);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("common.concurrency_conflict", await stale.CodeAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(ahmed, $"{Api}/{Language}/company", "en", "\"0\"")).StatusCode);
    }

    [Fact]
    public async Task TheAbsoluteTimeout_MayNotBeShorterThanTheIdleTimeout_AtAnyScope()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient admin = await factory.SignInAsAdminAsync();

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"{Api}/security.session.idleTimeoutMinutes/company", 720)).StatusCode);
        HttpResponseMessage tooLong = await PutAsync(ahmed, $"{Api}/security.session.idleTimeoutMinutes/company", 721);
        await AssertRefusedAsync(tooLong, HttpStatusCode.BadRequest, "configuration.value.dependency");
        var problem = JsonElement.Parse(await tooLong.Content.ReadAsStringAsync());
        Assert.Equal("security.session.absoluteTimeoutHours", problem.GetProperty("key").GetString());

        // A global change that would break the company's own idle timeout names the company.
        HttpResponseMessage global = await PutAsync(admin, $"{Api}/security.session.absoluteTimeoutHours/global", 11);
        await AssertRefusedAsync(global, HttpStatusCode.BadRequest, "configuration.value.dependency");
        Assert.True(JsonElement.Parse(await global.Content.ReadAsStringAsync()).TryGetProperty("companyId", out _));

        // Removing the company's idle override makes it valid again.
        Assert.Equal(HttpStatusCode.OK, (await ahmed.DeleteAsync(TestApi.Url($"{Api}/security.session.idleTimeoutMinutes/company"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, $"{Api}/security.session.absoluteTimeoutHours/global", 11)).StatusCode);
    }

    [Fact]
    public async Task ALockoutLimitChangedForTheCompany_AppliesToTheNextSignIn()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient anonymous = factory.CreateClient();
        // Read once so the old limit is cached; the write must clear it.
        await anonymous.PostAsJsonAsync(TestApi.Url(TestApi.Login), new { email = ApiFactory.Mohamed, password = "wrong-password" });

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(ahmed, $"{Api}/security.lockout.maxFailedAttempts/company", 3)).StatusCode);
        for (int i = 0; i < 2; i++)
        {
            await anonymous.PostAsJsonAsync(TestApi.Url(TestApi.Login), new { email = ApiFactory.Mohamed, password = "wrong-password" });
        }

        HttpResponseMessage locked = await anonymous.PostAsJsonAsync(TestApi.Url(TestApi.Login), new { email = ApiFactory.Mohamed, password = ApiFactory.DemoPassword });
        Assert.Equal("auth.locked_out", await locked.CodeAsync());
    }

    [Fact]
    public async Task TheSignInPage_ReadsTheCompanyLanguage_WithoutSigningIn()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient anonymous = factory.CreateClient();
        Assert.Equal("ar", (await (await anonymous.GetAsync(TestApi.Url($"{Api}/public"))).ReadAsync<JsonElement>()).GetProperty(Language).GetString());

        await PutAsync(ahmed, $"{Api}/{Language}/company", "en");

        JsonElement settings = await (await anonymous.GetAsync(TestApi.Url($"{Api}/public"))).ReadAsync<JsonElement>();
        Assert.Equal("en", settings.GetProperty(Language).GetString());
        Assert.Single(settings.EnumerateObject());
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string url, object value, string? ifMatch = null)
    {
        HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url(url)) { Content = JsonContent.Create(new { value }) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(ifMatch));
        }

        return client.SendAsync(request);
    }

    private static async Task<string?> EffectiveAsync(HttpClient client, Guid branchId)
    {
        client.WorkIn(branchId);
        JsonElement effective = await (await client.GetAsync(TestApi.Url($"{Api}/effective"))).ReadAsync<JsonElement>();
        client.WorkIn(null);
        return effective.GetProperty(Language).GetString();
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await response.CodeAsync());
    }
}
