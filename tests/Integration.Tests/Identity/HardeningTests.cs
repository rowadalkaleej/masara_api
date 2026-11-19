using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Integration.Tests.Identity;

/// <summary>B6 security pass: response headers, no caching, no secret in the audit or activity tables, and
/// every Identity endpoint in the OpenAPI document.</summary>
[Collection(ApiCollection.Name)]
public sealed class HardeningTests(ApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ApiResponses_CarryHardeningHeaders_AndAreNotCached()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        HttpResponseMessage response = await ahmed.GetAsync(TestApi.Url("/api/v1/identity/users"));

        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());

        HttpResponseMessage problem = await ahmed.GetAsync(TestApi.Url($"/api/v1/identity/users/{Guid.NewGuid()}"));
        Assert.True(problem.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NoPasswordTokenOrHash_IsStoredInAuditOrActivity()
    {
        const string chosen = "Chosen#2026-pass";
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid teacher = await factory.RoleIdAsync("teacher");
        Guid riyadh = await factory.BranchIdAsync("RUH");
        await ahmed.PostAsJsonAsync(TestApi.Url("/api/v1/identity/users"), new
        {
            fullName = "Redaction Check",
            email = "redact@masara.test",
            assignments = new[] { new { roleId = teacher, branchId = (Guid?)riyadh } },
        });
        string token = await factory.Emails.WaitForTokenAsync("redact@masara.test");
        using HttpClient anonymous = factory.CreateClient();
        await anonymous.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword = chosen });
        using HttpClient user = await factory.SignInAsync("redact@masara.test", chosen);
        await user.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/change-password"), new { currentPassword = chosen, newPassword = "Changed#2026-pass" });
        string hash = await factory.ScalarAsync<string>("select \"PasswordHash\" from identity.users where \"NormalizedEmail\" = 'REDACT@MASARA.TEST'");

        string audit = await factory.ScalarAsync<string>(
            "select coalesce(string_agg(coalesce(old_values::text, '') || coalesce(new_values::text, ''), ' '), '') from shared.audit_logs");
        string activity = await factory.ScalarAsync<string>(
            "select coalesce(string_agg(coalesce(\"Details\"::text, ''), ' '), '') from identity.security_events");

        foreach (string secret in new[] { chosen, "Changed#2026-pass", ApiFactory.DemoPassword, token, hash })
        {
            Assert.DoesNotContain(secret, audit, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, activity, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OpenApi_ListsEveryIdentityEndpoint()
    {
        using HttpClient client = factory.CreateClient();

        JsonElement document = await (await client.GetAsync(TestApi.Url("/openapi/v1.json"))).ReadAsync<JsonElement>();
        string[] paths = [.. document.GetProperty("paths").EnumerateObject().Select(p => p.Name)];

        foreach (string expected in new[]
        {
            "/api/v1/identity/auth/login", "/api/v1/identity/auth/forgot-password", "/api/v1/identity/auth/reset-password",
            "/api/v1/identity/auth/change-password", "/api/v1/identity/me", "/api/v1/identity/me/branches",
            "/api/v1/identity/me/permissions", "/api/v1/identity/me/image", "/api/v1/identity/me/sessions",
            "/api/v1/identity/users", "/api/v1/identity/users/{id}", "/api/v1/identity/users/{id}/access",
            "/api/v1/identity/users/{id}/reset-password", "/api/v1/identity/roles", "/api/v1/identity/permissions",
            "/api/v1/identity/security-events", "/api/v1/audit",
        })
        {
            Assert.Contains(expected, paths);
        }
    }
}
