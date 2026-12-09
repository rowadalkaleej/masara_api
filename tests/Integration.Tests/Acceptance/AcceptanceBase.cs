using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Acceptance;

/// <summary>
/// The BRD's acceptance criteria (§9, AC-001…AC-016), one class each, told with the BRD fixture (§4.5):
/// Ahmed administers the organization; Sara manages Riyadh and teaches in Jeddah; Mohamed is a specialist in Riyadh
/// and Dammam. Each class starts from a fresh database.
/// </summary>
[Collection(ApiCollection.Name)]
public abstract class AcceptanceBase(ApiFactory factory) : IAsyncLifetime
{
    protected const string NewPassword = "Fresh#2026-pass";

    protected ApiFactory Factory { get; } = factory;

    protected Guid Riyadh { get; private set; }

    protected Guid Jeddah { get; private set; }

    protected Guid Dammam { get; private set; }

    public async Task InitializeAsync()
    {
        await Factory.ResetDatabaseAsync();
        Riyadh = await Factory.BranchIdAsync("RUH");
        Jeddah = await Factory.BranchIdAsync("JED");
        Dammam = await Factory.BranchIdAsync("DMM");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    protected Task<HttpClient> AhmedAsync() => Factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

    protected static async Task<string[]> PermissionsAsync(HttpClient client) =>
        [.. (await (await client.GetAsync(TestApi.Url("/api/v1/identity/me/permissions"))).ReadAsync<JsonElement>())
            .GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!)];

    protected static async Task<string[]> BranchCodesAsync(HttpClient client) =>
        [.. (await (await client.GetAsync(TestApi.Url("/api/v1/organization/branches"))).ReadAsync<JsonElement>())
            .GetProperty("items").EnumerateArray().Select(b => b.GetProperty("code").GetString()!)];

    protected const string Settings = "/api/v1/configuration/settings";

    protected Task<HttpClient> AdminAsync() => Factory.SignInAsAdminAsync();

    protected Task<HttpClient> SaraAsync() => Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Riyadh);

    protected static Task<HttpResponseMessage> SetAsync(HttpClient client, string url, object value) =>
        client.PutAsJsonAsync(TestApi.Url($"{Settings}/{url}"), new { value });

    /// <summary>The rows of a settings screen by key.</summary>
    protected static async Task<Dictionary<string, JsonElement>> RowsAsync(HttpClient client, string screen) =>
        (await (await client.GetAsync(TestApi.Url($"{Settings}/{screen}"))).ReadAsync<JsonElement>())
            .EnumerateArray().ToDictionary(r => r.GetProperty("key").GetString()!);

    /// <summary>The shell's effective value of <paramref name="key"/> while working in <paramref name="branchId"/>.</summary>
    protected static async Task<string?> EffectiveAsync(HttpClient client, Guid? branchId, string key)
    {
        client.WorkIn(branchId);
        JsonElement effective = await (await client.GetAsync(TestApi.Url($"{Settings}/effective"))).ReadAsync<JsonElement>();
        return effective.GetProperty(key).GetString();
    }

    protected static Task<HttpResponseMessage> AssignAsync(HttpClient client, Guid userId, Guid roleId, Guid? branchId) =>
        client.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{userId}/access"), new { roleId, branchId });
}
