using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace Integration.Tests;

/// <summary>Shared helpers: signed-in clients, problem codes, and direct SQL reads for assertions.</summary>
internal static class TestApi
{
    public const string Login = "/api/v1/identity/auth/login";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>A client signed in as <paramref name="email"/>, optionally working in <paramref name="branchId"/>.</summary>
    public static async Task<HttpClient> SignInAsync(this ApiFactory factory, string email, string password, Guid? branchId = null)
    {
        HttpClient client = factory.CreateClient();
        HttpResponseMessage response = await client.PostAsJsonAsync(new Uri(Login, UriKind.Relative), new { email, password });
        response.EnsureSuccessStatusCode();
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        if (branchId is { } branch)
        {
            client.DefaultRequestHeaders.Add("X-Branch-Id", branch.ToString());
        }

        return client;
    }

    public static Task<HttpClient> SignInAsAdminAsync(this ApiFactory factory) =>
        factory.SignInAsync(ApiFactory.AdminEmail, ApiFactory.AdminPassword);

    public static void WorkIn(this HttpClient client, Guid? branchId)
    {
        client.DefaultRequestHeaders.Remove("X-Branch-Id");
        if (branchId is { } branch)
        {
            client.DefaultRequestHeaders.Add("X-Branch-Id", branch.ToString());
        }
    }

    public static async Task<string?> CodeAsync(this HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        return string.IsNullOrEmpty(text) ? null
            : JsonElement.Parse(text).TryGetProperty("code", out JsonElement code) ? code.GetString() : null;
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json))!;

    public static Uri Url(string path) => new(path, UriKind.Relative);

    public static async Task<T> ScalarAsync<T>(this ApiFactory factory, string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    public static async Task<Guid> BranchIdAsync(this ApiFactory factory, string code) =>
        await factory.ScalarAsync<Guid>("select \"Id\" from organization.branches where \"Code\" = @code", ("code", code));

    public static async Task<Guid> UserIdAsync(this ApiFactory factory, string email) =>
        await factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"NormalizedEmail\" = upper(@email)", ("email", email));

    public static async Task<Guid> RoleIdAsync(this ApiFactory factory, string systemKey) =>
        await factory.ScalarAsync<Guid>("select \"Id\" from identity.roles where \"SystemKey\" = @key", ("key", systemKey));
}
