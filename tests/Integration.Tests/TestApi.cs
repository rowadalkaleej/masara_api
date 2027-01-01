using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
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

    /// <summary>The address of a read of names by ids.</summary>
    public static string WithIds(string path, params Guid[] ids) => $"{path}?{string.Join('&', ids.Select(id => $"ids={id}"))}";

    /// <summary>Publishes, discards or applies a session form over the version that it has now.</summary>
    /// <param name="action"><c>publish</c>, <c>discard-draft</c> or <c>versions/{number}/apply-to-active</c>.</param>
    public static async Task<HttpResponseMessage> ChangeSessionFormAsync(this HttpClient client, Guid form, string action, object? body = null)
    {
        string url = $"/api/v1/catalog/session-forms/{form}";
        HttpResponseMessage seen = await client.GetAsync(Url(url));
        using HttpRequestMessage request = new(HttpMethod.Post, Url($"{url}/{action}")) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.IfMatch.Add(seen.Headers.ETag!);
        return await client.SendAsync(request);
    }

    /// <summary>Publishes the Draft of a session form. Until then no IEP is offered the form.</summary>
    public static async Task<JsonElement> PublishSessionFormAsync(this HttpClient client, Guid form, bool reachesActiveIeps = false)
    {
        HttpResponseMessage published = await client.ChangeSessionFormAsync(form, "publish", new { reachesActiveIeps });
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        return await published.ReadAsync<JsonElement>();
    }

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

    public static async Task<int> ExecuteAsync(this ApiFactory factory, string sql, params (string Name, object Value)[] parameters)
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(sql, connection);
        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>Gives <paramref name="test"/> the connection string of an empty database, and drops it afterwards. Its name
    /// starts with that of this database, so that <see cref="TestDatabases"/> finds it when the run is stopped.</summary>
    public static async Task WithOwnDatabaseAsync(this ApiFactory factory, Func<string, Task> test)
    {
        NpgsqlConnectionStringBuilder own = new(factory.ConnectionString) { Pooling = false };
        own.Database = $"{own.Database}_{Guid.NewGuid():N}";
        await factory.ExecuteAsync($"create database {TestDatabases.Quoted(own.Database)}");
        try
        {
            await test(own.ConnectionString);
        }
        catch
        {
            try
            {
                await TestDatabases.DropAsync(factory.ConnectionString, own.Database);
            }
            catch (NpgsqlException)
            {
                // What is wrong in the test says more than this.
            }

            throw;
        }

        await TestDatabases.DropAsync(factory.ConnectionString, own.Database);
    }

    /// <summary>How many requests wait for a lock in this database. Another run of the tests may have a database of its own on
    /// the same server, so the locks of the whole server say nothing here.</summary>
    public static Task<long> WaitingRequestsAsync(this ApiFactory factory) => factory.ScalarAsync<long>(
        "select count(*) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'");

    /// <summary>Sends a request while <paramref name="sql"/> is done but not committed: the request passes the check, waits
    /// on the database, and is answered after the commit.</summary>
    public static async Task<HttpResponseMessage> SendWhileAnotherCommitsAsync(
        this ApiFactory factory, string sql, (string Name, object Value)[] parameters, Func<Task<HttpResponseMessage>> send) =>
        (await factory.SendInTurnWhileAnotherCommitsAsync(sql, parameters, send))[0];

    /// <summary>Sends requests while <paramref name="sql"/> is done but not committed, each once those before it wait. They are
    /// answered after the commit. Those that wait for the same lock get it in the order they were sent.</summary>
    public static async Task<HttpResponseMessage[]> SendInTurnWhileAnotherCommitsAsync(
        this ApiFactory factory, string sql, (string Name, object Value)[] parameters, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction rival = await connection.BeginTransactionAsync();
        await using (NpgsqlCommand change = new(sql, connection, rival))
        {
            foreach ((string name, object value) in parameters)
            {
                change.Parameters.AddWithValue(name, value);
            }

            await change.ExecuteNonQueryAsync();
        }

        List<Task<HttpResponseMessage>> sending = [];
        foreach (Func<Task<HttpResponseMessage>> send in requests)
        {
            sending.Add(send());
            for (int i = 0; await factory.WaitingRequestsAsync() < sending.Count; i++)
            {
                Assert.True(i < 200 && !sending[^1].IsCompleted, "The request did not wait for the other one.");
                await Task.Delay(50);
            }
        }

        await rival.CommitAsync();
        return await Task.WhenAll(sending);
    }

    public static async Task<Guid> BranchIdAsync(this ApiFactory factory, string code) =>
        await factory.ScalarAsync<Guid>("select \"Id\" from organization.branches where \"Code\" = @code", ("code", code));

    public static async Task<Guid> UserIdAsync(this ApiFactory factory, string email) =>
        await factory.ScalarAsync<Guid>("select \"Id\" from identity.users where \"NormalizedEmail\" = upper(@email)", ("email", email));

    /// <summary>Gives a user an English name beside the one they have.</summary>
    public static Task SetNameEnAsync(this ApiFactory factory, string email, string nameEn) => factory.ExecuteAsync(
        "update identity.users set \"FullNameEn\" = @name where \"NormalizedEmail\" = upper(@email)", ("name", nameEn), ("email", email));

    public static async Task<Guid> RoleIdAsync(this ApiFactory factory, string systemKey) =>
        await factory.ScalarAsync<Guid>("select \"Id\" from identity.roles where \"SystemKey\" = @key", ("key", systemKey));

    /// <summary>A 1×1 PNG header: enough for the content sniffer.</summary>
    public static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89,
    ];

    /// <summary>Posts <paramref name="content"/> as the multipart <c>file</c> field.</summary>
    public static Task<HttpResponseMessage> UploadAsync(this HttpClient client, string url, byte[] content, string fileName = "logo.png")
    {
        MultipartFormDataContent form = [];
        ByteArrayContent file = new(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", fileName);
        return client.PostAsync(Url(url), form);
    }

    /// <summary>What an approval leaves behind, in one statement and without a Branch Manager, because most tests only need a
    /// Supervisor who works. The assignment keeps the id that the request answered.</summary>
    public static Task ApproveWaitingAsync(this ApiFactory factory, Guid userId) => factory.ExecuteAsync("""
        with approved as (delete from identity.supervisor_appointments where "UserId" = @u returning *),
        given as (
            insert into identity.user_role_assignments ("Id", "UserId", "RoleId", "ScopeType", "ScopeId", "AssignedAt", "AssignedBy")
            select a."Id", a."UserId", r."Id", 'Branch', a."BranchId", a."AppointedAt", a."AppointedBy"
            from approved a join identity.roles r on r."SystemKey" = 'branch_special_education_supervisor'
            returning "UserId")
        update identity.users set "AccessStamp" = gen_random_uuid() where "Id" in (select "UserId" from given)
        """, ("u", userId));

    /// <summary>Delivers pending outbox messages now (background loops are off in tests).</summary>
    public static Task ProcessOutboxAsync(this ApiFactory factory) =>
        factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .OfType<BuildingBlocks.Outbox.OutboxProcessor>().Single()
            .ProcessPendingAsync(CancellationToken.None);
}
