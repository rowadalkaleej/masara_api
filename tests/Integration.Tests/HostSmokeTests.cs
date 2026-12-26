using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using BuildingBlocks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Integration.Tests;

[Collection(ApiCollection.Name)]
public class HostSmokeTests(ApiFactory factory)
{
    [Fact]
    public async Task Health_IsAnonymousAndHealthy()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri("/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedRoute_WithoutToken_Returns401()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(new Uri("/api/v1/identity/me", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedRoute_WithAValidlySignedTokenForNoSession_Returns401SessionExpired()
    {
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", MintToken(Guid.CreateVersion7(), Guid.CreateVersion7()));

        HttpResponseMessage response = await client.GetAsync(new Uri("/api/v1/identity/me", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Problem? problem = await response.Content.ReadFromJsonAsync<Problem>();
        Assert.Equal("auth.session_expired", problem?.Code);
    }

    [Fact]
    [Trait("Category", "Lists")]
    public void Host_RegistersAllModules()
    {
        IEnumerable<IModulePermissions> modules = factory.Services.GetServices<IModulePermissions>();

        // "Audit" is the cross-module audit reader's permission set, registered by Identity.
        Assert.Equal(["Identity", "Audit", "Organization", "Configuration", "Catalog", "Education", "Students", "Diagnosis", "Notifications", "Iep", "Conversations"], modules.Select(m => m.Module));
    }

    [Fact]
    public async Task Startup_MigratesTheSharedSchema()
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(
            "select table_name from information_schema.tables where table_schema = 'shared' order by table_name",
            connection);
        List<string> tables = [];
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Contains("outbox_messages", tables);
        Assert.Contains("inbox_messages", tables);
        Assert.Contains("audit_logs", tables);

        // Respawn can reset a migrated database (used by every later test class).
        await factory.ResetDatabaseAsync();
    }

    private static string MintToken(Guid userId, Guid sessionId)
    {
        SigningCredentials credentials = new(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.SigningKey)), SecurityAlgorithms.HmacSha256);
        JwtSecurityToken token = new(
            issuer: ApiFactory.Issuer,
            audience: ApiFactory.Audience,
            claims:
            [
                new(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new(JwtRegisteredClaimNames.Sid, sessionId.ToString()),
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed record Problem(string? Code);
}
