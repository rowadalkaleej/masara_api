using System.Net;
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

    /// <summary>Gives the role. A Supervisor works at once, as if a Branch Manager had approved: see <see cref="AppointAsync"/>.</summary>
    protected async Task<HttpResponseMessage> AssignAsync(HttpClient client, Guid userId, Guid roleId, Guid? branchId)
    {
        HttpResponseMessage response = await AppointAsync(client, userId, roleId, branchId);
        await Factory.ApproveWaitingAsync(userId);
        return response;
    }

    /// <summary>Gives the role and approves nothing: the appointment of a Supervisor waits.</summary>
    protected static Task<HttpResponseMessage> AppointAsync(HttpClient client, Guid userId, Guid roleId, Guid? branchId) =>
        client.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{userId}/access"), new { roleId, branchId });

    /// <summary>Creates the user with the role, in each of the branches (none: organization-wide). A Supervisor works at once.</summary>
    protected async Task<Guid> CreateUserAsync(HttpClient client, string name, string roleKey, params Guid[] branches)
    {
        Guid roleId = await Factory.RoleIdAsync(roleKey);
        return await CreateUserAsync(client, name, branches.Length == 0 ? [(roleId, null)] : [.. branches.Select(b => (roleId, (Guid?)b))]);
    }

    /// <summary>As above, with any roles, each in a branch or organization-wide.</summary>
    protected async Task<Guid> CreateUserAsync(HttpClient client, string name, params (Guid RoleId, Guid? BranchId)[] assignments)
    {
        JsonElement created = await Students.SchoolWorld.SendAsync(client, HttpMethod.Post, "/api/v1/identity/users", new
        {
            fullName = name,
            email = $"{name}@masara.test",
            assignments = assignments.Select(a => new { roleId = a.RoleId, branchId = a.BranchId }).ToArray(),
            sendInvitation = false,
        }, HttpStatusCode.Created);
        temporaryPasswords[name] = created.GetProperty("temporaryPassword").GetString()!;
        Guid userId = created.GetProperty("user").GetProperty("id").GetGuid();
        await Factory.ApproveWaitingAsync(userId);
        return userId;
    }

    private readonly Dictionary<string, string> temporaryPasswords = [];

    /// <summary>Creates a staff user with the role in the branch (none: organization-wide) and signs them in there.</summary>
    protected async Task<HttpClient> StaffAsync(HttpClient ahmed, string name, string role, Guid? branch = null)
    {
        await CreateUserAsync(ahmed, name, role, branch is { } id ? [id] : []);
        return await SignInNewUserAsync(name, branch);
    }

    protected static async Task AssertRefusedAsync(HttpStatusCode status, string code, Task<HttpResponseMessage> request)
    {
        HttpResponseMessage response = await request;
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Equal(code, JsonElement.Parse(text).GetProperty("code").GetString());
    }

    /// <summary>Signs in a user made by <see cref="CreateUserAsync"/>, changing the temporary password first.</summary>
    protected async Task<HttpClient> SignInNewUserAsync(string name, Guid? branchId = null)
    {
        using (HttpClient first = await Factory.SignInAsync($"{name}@masara.test", temporaryPasswords[name]))
        {
            HttpResponseMessage changed = await first.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/change-password"),
                new { currentPassword = temporaryPasswords[name], newPassword = NewPassword });
            Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());
        }

        return await Factory.SignInAsync($"{name}@masara.test", NewPassword, branchId);
    }
}
