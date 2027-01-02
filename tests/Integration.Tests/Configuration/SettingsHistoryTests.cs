using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Configuration;

/// <summary>C3: Settings History (BR-CFG-008, BR-012): one row per change, masking (decision D5), branch
/// visibility and filters.</summary>
[Collection(ApiCollection.Name)]
public sealed class SettingsHistoryTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Api = "/api/v1/configuration";
    private const string Language = "localization.defaultLanguage";

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task EveryChangeType_WritesOneRow_WithTheLevelsOwnValues()
    {
        Guid jeddah = await factory.BranchIdAsync("JED");
        using HttpClient admin = await factory.SignInAsAdminAsync();
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        await factory.SetNameEnAsync(ApiFactory.Ahmed, "Ahmed in English");

        await PutAsync(admin, $"{Api}/settings/{Language}/global", "en");
        await PutAsync(ahmed, $"{Api}/settings/{Language}/branches/{jeddah}", "en");
        await PutAsync(ahmed, $"{Api}/settings/{Language}/branches/{jeddah}", "ar");
        await PutAsync(ahmed, $"{Api}/settings/{Language}/branches/{jeddah}", "ar"); // unchanged: no row
        await ahmed.DeleteAsync(TestApi.Url($"{Api}/settings/{Language}/branches/{jeddah}"));

        JsonElement page = await (await ahmed.GetAsync(TestApi.Url($"{Api}/history?key={Language}"))).ReadAsync<JsonElement>();
        JsonElement[] items = [.. page.GetProperty("items").EnumerateArray()];

        Assert.Equal(4, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(["overrideRemoved", "overrideUpdated", "overrideSet", "globalUpdated"], items.Select(i => i.GetProperty("changeType").GetString()));
        Assert.Equal("ar", items[0].GetProperty("oldValue").GetString());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("newValue").ValueKind);
        Assert.Equal("en", items[1].GetProperty("oldValue").GetString());
        Assert.Equal("JED", items[1].GetProperty("branchCode").GetString());
        Assert.Equal(ApiFactory.Ahmed, items[1].GetProperty("changedByEmail").GetString());
        Assert.Equal(("Ahmed Al-Harbi", "Ahmed in English"), (items[1].GetProperty("changedByName").GetString(), items[1].GetProperty("changedByNameEn").GetString()));
        Assert.Equal("settings.localization.defaultLanguage.label", items[1].GetProperty("labelKey").GetString());
        Assert.Equal(JsonValueKind.Null, items[3].GetProperty("oldValue").ValueKind);
        Assert.Equal("global", items[3].GetProperty("level").GetString());
    }

    [Fact]
    public async Task ASensitiveSetting_IsNeverReturnedOrKept()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        HttpResponseMessage set = await PutAsync(ahmed, $"{Api}/settings/{TestSettings.Secret}/global", "s3cret-value");
        JsonElement row = await set.ReadAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("value").ValueKind);
        Assert.True(row.GetProperty("isSensitive").GetBoolean());
        Assert.True(row.GetProperty("isOverridden").GetBoolean());

        JsonElement change = (await (await ahmed.GetAsync(TestApi.Url($"{Api}/history?key={TestSettings.Secret}"))).ReadAsync<JsonElement>())
            .GetProperty("items")[0];
        Assert.True(change.GetProperty("masked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("newValue").ValueKind);
        Assert.Equal(0L, await factory.ScalarAsync<long>(
            "select count(*) from configuration.setting_changes where \"NewValue\" is not null and \"DefinitionKey\" = 'test.secret'"));
    }

    [Fact]
    public async Task ABranchManager_SeesGlobalAndTheirBranches_Only()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        Guid jeddah = await factory.BranchIdAsync("JED");
        Guid dammam = await factory.BranchIdAsync("DMM");
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        await PutAsync(ahmed, $"{Api}/settings/{Language}/global", "en");
        foreach (Guid branch in new[] { riyadh, jeddah, dammam })
        {
            await PutAsync(ahmed, $"{Api}/settings/{Language}/branches/{branch}", "ar");
        }

        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);
        JsonElement page = await (await sara.GetAsync(TestApi.Url($"{Api}/history"))).ReadAsync<JsonElement>();
        string?[] codes = [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("branchCode").GetString())];

        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Contains("RUH", codes);
        Assert.Contains(codes, c => c is null);
        JsonElement other = await (await sara.GetAsync(TestApi.Url($"{Api}/history?branchId={dammam}"))).ReadAsync<JsonElement>();
        Assert.Equal(0, other.GetProperty("totalCount").GetInt32());

        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, riyadh);
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync(TestApi.Url($"{Api}/history"))).StatusCode);
    }

    [Fact]
    public async Task Filters_Combine()
    {
        Guid riyadh = await factory.BranchIdAsync("RUH");
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient admin = await factory.SignInAsAdminAsync();
        await PutAsync(ahmed, $"{Api}/settings/{Language}/branches/{riyadh}", "en");
        await PutAsync(ahmed, $"{Api}/settings/security.lockout.maxFailedAttempts/global", 4);
        await PutAsync(admin, $"{Api}/settings/security.lockout.maxFailedAttempts/global", 6);
        Guid ahmedId = await factory.UserIdAsync(ApiFactory.Ahmed);

        Assert.Equal(2, await CountAsync(ahmed, "category=security"));
        Assert.Equal(2, await CountAsync(ahmed, "category=security&level=global"));
        Assert.Equal(1, await CountAsync(ahmed, $"level=branch&branchId={riyadh}"));
        Assert.Equal(2, await CountAsync(ahmed, $"userId={ahmedId}"));
        Assert.Equal(1, await CountAsync(ahmed, $"userId={ahmedId}&category=localization"));
        Assert.Equal(0, await CountAsync(ahmed, $"from={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"))}"));
        Assert.Equal(3, await CountAsync(ahmed, $"to={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"))}"));
    }

    private static async Task<int> CountAsync(HttpClient client, string filter)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url($"{Api}/history?{filter}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadAsync<JsonElement>()).GetProperty("totalCount").GetInt32();
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string url, object value) =>
        client.PutAsJsonAsync(TestApi.Url(url), new { value });
}
