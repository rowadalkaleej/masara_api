using System.Net;
using System.Text.Json;

namespace Integration.Tests.Configuration;

/// <summary>C1: categories, the two settings screens and the shell's effective settings (BR-CFG-001, BR-CFG-005).</summary>
[Collection(ApiCollection.Name)]
public sealed class SettingsReadTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Api = "/api/v1/configuration";

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    [Trait("Category", "Lists")]
    public async Task Definitions_AreSyncedAtStartUp()
    {
        long count = await factory.ScalarAsync<long>("select count(*) from configuration.setting_definitions where \"IsVisible\"");
        string? module = await factory.ScalarAsync<string?>(
            "select \"Module\" from configuration.setting_definitions where \"Key\" = 'security.password.minLength'");

        Assert.Equal(27, count); // 25 real ones and the test host's two
        Assert.Equal("Identity", module);
    }

    [Fact]
    [Trait("Category", "Lists")]
    public async Task Categories_AreOnlyThoseWithSettings()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        JsonElement categories = await (await ahmed.GetAsync(TestApi.Url($"{Api}/categories"))).ReadAsync<JsonElement>();

        Assert.Equal(["general", "localization", "security", "notifications", "academic", "studentManagement", "specialEducation", "documents"], categories.EnumerateArray().Select(c => c.GetProperty("category").GetString()));
        Assert.Equal(5, categories[1].GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task GlobalSettings_ShowValueSourceAndEditRights_ForTheOrganizationAdministrator()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        Dictionary<string, JsonElement> rows = await RowsAsync(ahmed, $"{Api}/settings/global");

        JsonElement language = rows["localization.defaultLanguage"];
        Assert.Equal("ar", language.GetProperty("value").GetString());
        Assert.Equal("default", language.GetProperty("source").GetString());
        Assert.True(language.GetProperty("canEdit").GetBoolean());
        Assert.False(language.GetProperty("isOverridden").GetBoolean());
        Assert.Equal("settings.localization.defaultLanguage.label", language.GetProperty("labelKey").GetString());

        JsonElement accessToken = rows["security.session.accessTokenMinutes"];
        Assert.Equal(15, accessToken.GetProperty("value").GetInt32());
        Assert.True(accessToken.GetProperty("canEdit").GetBoolean());

        JsonElement supportEmail = rows["general.supportEmail"];
        Assert.Equal(JsonValueKind.Null, supportEmail.GetProperty("value").ValueKind);
        Assert.False(supportEmail.GetProperty("constraints").GetProperty("isRequired").GetBoolean());
    }

    [Fact]
    public async Task BranchSettings_InheritTheGlobalValue_AndReflectBranchRights()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        Guid jeddah = await factory.BranchIdAsync("JED");
        await StoreAsync("localization.defaultLanguage", "Global", null, "\"ar\"");
        await StoreAsync("localization.defaultLanguage", "Branch", jeddah, "\"en\"");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);

        JsonElement inRiyadh = (await RowsAsync(sara, $"{Api}/settings/branches/{riyadh}"))["localization.defaultLanguage"];
        Assert.Equal("ar", inRiyadh.GetProperty("value").GetString());
        Assert.Equal("global", inRiyadh.GetProperty("source").GetString());
        Assert.True(inRiyadh.GetProperty("canEdit").GetBoolean());

        JsonElement inJeddah = (await RowsAsync(sara, $"{Api}/settings/branches/{jeddah}"))["localization.defaultLanguage"];
        Assert.Equal("en", inJeddah.GetProperty("value").GetString());
        Assert.Equal("branch", inJeddah.GetProperty("source").GetString());
        Assert.Equal("ar", inJeddah.GetProperty("inheritedValue").GetString());
        Assert.Equal("global", inJeddah.GetProperty("inheritedFrom").GetString());
        Assert.True(inJeddah.GetProperty("isOverridden").GetBoolean());
        Assert.NotEqual(0u, inJeddah.GetProperty("version").GetUInt32());
        Assert.Equal("noPermission", inJeddah.GetProperty("readOnlyReason").GetString());

        JsonElement lockout = (await RowsAsync(sara, $"{Api}/settings/branches/{riyadh}"))["security.lockout.maxFailedAttempts"];
        Assert.Equal("notOverridable", lockout.GetProperty("readOnlyReason").GetString());
    }

    [Fact]
    public async Task ABranchOutsideTheCallersScope_IsNotFound()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        Guid dammam = await factory.BranchIdAsync("DMM");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);

        HttpResponseMessage response = await sara.GetAsync(TestApi.Url($"{Api}/settings/branches/{dammam}"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GlobalSettings_NeedOrganizationWideAccess()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        using HttpClient admin = await factory.SignInAsAdminAsync();

        HttpResponseMessage global = await sara.GetAsync(TestApi.Url($"{Api}/settings/global"));
        Assert.Equal(HttpStatusCode.Forbidden, global.StatusCode);
        Assert.Equal("configuration.settings.organization_wide_only", await global.CodeAsync());

        JsonElement token = (await RowsAsync(admin, $"{Api}/settings/global"))["security.session.accessTokenMinutes"];
        Assert.Equal(15, token.GetProperty("value").GetInt32());
        Assert.True(token.GetProperty("canEdit").GetBoolean());
    }

    [Fact]
    public async Task EffectiveSettings_FollowTheActiveBranch_AndReturnOnlyTheShellKeys()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        Guid jeddah = await factory.BranchIdAsync("JED");
        await StoreAsync("localization.timeZone", "Branch", jeddah, "\"Asia/Dubai\"");
        await StoreAsync("catalog.showReviewBadges", "Global", null, "false");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);

        JsonElement inRiyadh = await (await sara.GetAsync(TestApi.Url($"{Api}/settings/effective"))).ReadAsync<JsonElement>();
        sara.WorkIn(jeddah);
        JsonElement inJeddah = await (await sara.GetAsync(TestApi.Url($"{Api}/settings/effective"))).ReadAsync<JsonElement>();

        Assert.Equal("Asia/Riyadh", inRiyadh.GetProperty("localization.timeZone").GetString());
        Assert.Equal("Asia/Dubai", inJeddah.GetProperty("localization.timeZone").GetString());
        Assert.All([inRiyadh, inJeddah], s => Assert.False(s.GetProperty("catalog.showReviewBadges").GetBoolean()));
        Assert.Equal(
            ["catalog.showReviewBadges", "localization.calendar", "localization.dateFormat", "localization.defaultLanguage", "localization.timeZone", "localization.weekStartDay"],
            inRiyadh.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(TestApi.Url($"{Api}/settings/effective"))).StatusCode);
    }

    [Fact]
    public async Task EffectiveSettings_WithoutAnActiveBranch_AreTheOrganizations()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        await StoreAsync("localization.dateFormat", "Global", null, "\"yyyy-MM-dd\"");
        await StoreAsync("localization.dateFormat", "Branch", riyadh, "\"MM/dd/yyyy\"");
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        JsonElement noBranch = await (await sara.GetAsync(TestApi.Url($"{Api}/settings/effective"))).ReadAsync<JsonElement>();
        sara.WorkIn(riyadh);
        JsonElement inRiyadh = await (await sara.GetAsync(TestApi.Url($"{Api}/settings/effective"))).ReadAsync<JsonElement>();

        Assert.Equal("yyyy-MM-dd", noBranch.GetProperty("localization.dateFormat").GetString());
        Assert.Equal("MM/dd/yyyy", inRiyadh.GetProperty("localization.dateFormat").GetString());
    }

    [Fact]
    public async Task AValueAtALevelTheDefinitionNoLongerAllows_IsIgnoredAndFlagged()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        await StoreAsync("security.lockout.maxFailedAttempts", "Branch", riyadh, "9");
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        JsonElement row = (await RowsAsync(ahmed, $"{Api}/settings/branches/{riyadh}"))["security.lockout.maxFailedAttempts"];

        Assert.Equal(5, row.GetProperty("value").GetInt32());
        Assert.True(row.GetProperty("ignoredOverride").GetBoolean());
        Assert.False(row.GetProperty("isOverridden").GetBoolean());
    }

    private static async Task<Dictionary<string, JsonElement>> RowsAsync(HttpClient client, string url)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(url));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement rows = await response.ReadAsync<JsonElement>();
        return rows.EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!);
    }

    private Task<int> StoreAsync(string key, string level, Guid? scopeId, string json) =>
        factory.ExecuteAsync(
            "insert into configuration.setting_values (\"Id\", \"DefinitionKey\", \"ScopeLevel\", \"ScopeId\", \"Value\", \"UpdatedAt\") " +
            "values (@id, @key, @level, @scope, @value::jsonb, now())",
            ("id", Guid.CreateVersion7()), ("key", key), ("level", level), ("scope", (object?)scopeId ?? DBNull.Value), ("value", json));
}
