using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Tests.Identity;

/// <summary>B1: sign-in, lockout, refresh rotation, sign-out and the per-request session check
/// (BR-IAM-002, AC-003).</summary>
[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Login = "/api/v1/identity/auth/login";
    private const string Refresh = "/api/v1/identity/auth/refresh";
    private const string Logout = "/api/v1/identity/auth/logout";
    private const string Me = "/api/v1/identity/me";
    private const string WrongPassword = "Wrong#2026-pass";

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SeededAdmin_SignsIn_AndReadsTheirProfile()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AuthBody body = (await response.Content.ReadFromJsonAsync<AuthBody>())!;
        Assert.False(string.IsNullOrEmpty(body.AccessToken));
        Assert.True(body.ExpiresAt > DateTimeOffset.UtcNow);
        Assert.Equal(ApiFactory.AdminEmail, body.User.Email);
        Assert.DoesNotContain("refreshToken", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("masara_refresh=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/identity/auth", cookie, StringComparison.OrdinalIgnoreCase);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        MeBody? me = await client.GetFromJsonAsync<MeBody>(new Uri(Me, UriKind.Relative));
        Assert.Equal("Platform Administrator", me?.FullName);
        Assert.False(me?.MustChangePassword);

        Assert.Equal(["LoginSucceeded"], await EventTypesAsync());
    }

    [Fact]
    public async Task EmailIsCaseInsensitive()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await LoginAsync(client, "  ADMIN@Masara.Test ", ApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WrongPassword_AndUnknownEmail_GetTheSameError_AndAreRecorded()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage wrong = await LoginAsync(client, ApiFactory.AdminEmail, WrongPassword);
        HttpResponseMessage unknown = await LoginAsync(client, "nobody@masara.test", WrongPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal("auth.invalid_credentials", await CodeAsync(wrong));
        Assert.Equal("auth.invalid_credentials", await CodeAsync(unknown));

        List<EventRow> events = await EventsAsync();
        Assert.All(events, e => Assert.Equal("LoginFailed", e.Type));
        Assert.Contains(events, e => e.Reason == "bad_password" && e.TargetUserId is not null);
        Assert.Contains(events, e => e.Reason == "unknown_user" && e.TargetEmail == "NOBODY@MASARA.TEST");
        Assert.All(events, e => Assert.Null(e.ActorUserId));
    }

    [Fact]
    public async Task FiveWrongPasswords_LockTheAccount_UntilTheLockoutPasses()
    {
        using HttpClient client = factory.CreateClient();

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            Assert.Equal("auth.invalid_credentials",
                await CodeAsync(await LoginAsync(client, ApiFactory.AdminEmail, WrongPassword)));
        }

        HttpResponseMessage fifth = await LoginAsync(client, ApiFactory.AdminEmail, WrongPassword);
        JsonElement problem = await ProblemAsync(fifth);
        Assert.Equal("auth.locked_out", problem.GetProperty("code").GetString());
        Assert.Equal(15 * 60, problem.GetProperty("retryAfterSeconds").GetInt32());

        // The right password is refused while locked.
        Assert.Equal("auth.locked_out",
            await CodeAsync(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword)));

        factory.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.OK,
            (await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword)).StatusCode);

        List<EventRow> events = await EventsAsync();
        Assert.Single(events, e => e.Type == "AccountLockedOut");
        Assert.Single(events, e => e.Type == "LoginFailed" && e.Reason == "locked_out");
        Assert.Equal(5, events.Count(e => e.Type == "LoginFailed" && e.Reason == "bad_password"));
        Assert.Single(events, e => e.Type == "LoginSucceeded");
    }

    [Fact]
    public async Task DeactivatedUser_WithTheRightPassword_IsToldTheAccountIsInactive()
    {
        await ExecuteAsync("update identity.users set \"IsActive\" = false");
        using HttpClient client = factory.CreateClient();

        Assert.Equal("auth.inactive",
            await CodeAsync(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword)));
        // Without the password nothing about the account is revealed.
        Assert.Equal("auth.invalid_credentials",
            await CodeAsync(await LoginAsync(client, ApiFactory.AdminEmail, WrongPassword)));
        Assert.Contains(await EventsAsync(), e => e.Type == "LoginFailed" && e.Reason == "inactive");
    }

    [Fact]
    public async Task EmptyFields_AreAValidationError()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await LoginAsync(client, "", "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("errors").GetArrayLength());
    }

    /// <summary>The form of "My profile" starts with what the session sent, so a field that is missing there is lost at the next save.</summary>
    [Fact]
    public async Task TheSession_SendsTheWholeProfile_SoASaveThatStartsFromItLosesNothing()
    {
        using HttpClient client = factory.CreateClient();
        await factory.SetNameEnAsync(ApiFactory.Sara, "Sara in English");
        await factory.ExecuteAsync(
            "update identity.users set \"PhoneNumber\" = '+966555555551', \"PreferredLanguage\" = 'ar' where \"NormalizedEmail\" = upper(@email)", ("email", ApiFactory.Sara));

        HttpResponseMessage login = await LoginAsync(client, ApiFactory.Sara, ApiFactory.DemoPassword);
        JsonElement signedIn = await login.ReadAsync<JsonElement>();
        JsonElement refreshed = await (await RefreshAsync(client, RefreshCookieOf(login))).ReadAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.GetProperty("accessToken").GetString());
        string me = await client.GetStringAsync(new Uri(Me, UriKind.Relative));

        JsonElement user = refreshed.GetProperty("user");
        Assert.Equal("Sara in English", user.GetProperty("fullNameEn").GetString());
        Assert.Equal(user.GetRawText(), signedIn.GetProperty("user").GetRawText());
        Assert.Equal(user.GetRawText(), me);

        HttpResponseMessage saved = await client.PutAsJsonAsync(new Uri(Me, UriKind.Relative), new
        {
            fullName = user.GetProperty("fullName").GetString(),
            fullNameEn = user.GetProperty("fullNameEn").GetString(),
            phoneNumber = "+966555555552",
            preferredLanguage = user.GetProperty("preferredLanguage").GetString(),
        });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(
            user.GetRawText().Replace("966555555551", "966555555552", StringComparison.Ordinal), await client.GetStringAsync(new Uri(Me, UriKind.Relative)));
    }

    [Fact]
    public async Task Refresh_RotatesTheToken_AndReplayingTheOldOneEndsTheSession()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage login = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        string first = RefreshCookieOf(login);

        HttpResponseMessage refreshed = await RefreshAsync(client, first);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        string second = RefreshCookieOf(refreshed);
        Assert.NotEqual(first, second);
        AuthBody body = (await refreshed.Content.ReadFromJsonAsync<AuthBody>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri(Me, UriKind.Relative))).StatusCode);

        // Past the race leeway, the rotated-out token is treated as stolen: the sign-in is revoked.
        factory.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal("auth.refresh_reused", await CodeAsync(await RefreshAsync(client, first)));
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, second)));

        Assert.Contains(await EventsAsync(), e => e.Type == "SessionRevoked" && e.Reason == "refresh_reused");
    }

    [Fact]
    public async Task Refresh_RacingWithinTheLeeway_DoesNotEndTheSession()
    {
        using HttpClient client = factory.CreateClient();
        string first = RefreshCookieOf(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword));

        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, first)).StatusCode);
        HttpResponseMessage racing = await RefreshAsync(client, first);

        Assert.Equal(HttpStatusCode.OK, racing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, RefreshCookieOf(racing))).StatusCode);
    }

    [Fact]
    public async Task Refresh_TwoAtTheSameMoment_BothTokensStayKnownToTheSession()
    {
        using HttpClient client = factory.CreateClient();
        string first = RefreshCookieOf(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword));

        HttpResponseMessage[] racing = await Task.WhenAll(RefreshAsync(client, first), RefreshAsync(client, first));

        Assert.All(racing, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        // Whichever response the browser keeps, its token is the session's current or just-rotated one, never
        // a token the last write overwrote.
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(
            "SELECT \"RefreshTokenHash\", \"PreviousTokenHash\" FROM identity.user_sessions", connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        byte[][] known = [(byte[])reader[0], (byte[])reader[1]];
        foreach (HttpResponseMessage response in racing)
        {
            byte[] hash = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(RefreshCookieOf(response)));
            Assert.Contains(known, k => k.AsSpan().SequenceEqual(hash));
        }
    }

    /// <summary>The web app refreshes by a timer, for the bell and for the live connection too. Not even a client that says
    /// nothing about the user is kept signed in by it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Refresh_OfAnUntouchedTab_DoesNotKeepTheUserSignedIn(bool tellsIdleTime)
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage last = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        for (int minutes = 14; minutes < 60; minutes += 14)
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(14));
            last = await RefreshAsync(client, RefreshCookieOf(last), tellsIdleTime ? minutes * 60 : null);
            Assert.Equal(HttpStatusCode.OK, last.StatusCode);
            await AssertEndsInAsync(last, minutes: 60 - minutes, activityExtends: true);
        }

        // Requests are not activity either.
        AuthBody body = (await last.Content.ReadFromJsonAsync<AuthBody>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri(Me, UriKind.Relative))).StatusCode);

        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        HttpResponseMessage refused = await RefreshAsync(client, RefreshCookieOf(last));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("auth.session_expired", await CodeAsync(refused));
    }

    [Fact]
    public async Task Refresh_OfAUserWhoKeepsWorking_LastsUntilTheAbsoluteLimit()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage last = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        await AssertEndsInAsync(last, minutes: 60, activityExtends: true);
        for (int minutes = 50; minutes < 12 * 60; minutes += 50)
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(50));
            last = await RefreshAsync(client, RefreshCookieOf(last), idleSeconds: 0);
            Assert.Equal(HttpStatusCode.OK, last.StatusCode);
        }

        // 11 hours and 40 minutes: nothing the user does helps from here.
        await AssertEndsInAsync(last, minutes: 20, activityExtends: false);
        factory.Clock.Advance(TimeSpan.FromMinutes(21));
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(last), idleSeconds: 0)));
    }

    [Fact]
    public async Task Refresh_FollowsAChangedIdleTimeout()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage last = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        using HttpClient admin = await factory.SignInAsync(ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        await SetIdleTimeoutAsync(admin, 90);
        factory.Clock.Advance(TimeSpan.FromMinutes(14));
        last = await RefreshAsync(client, RefreshCookieOf(last), idleSeconds: 14 * 60);
        await AssertEndsInAsync(last, minutes: 76, activityExtends: true);

        // Already idle for longer than the new limit.
        await SetIdleTimeoutAsync(admin, 5);
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(last), idleSeconds: 14 * 60)));
    }

    [Fact]
    public async Task Refresh_WithoutACookie_Is401()
    {
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PostAsync(new Uri(Refresh, UriKind.Relative), null);

        Assert.Equal("auth.session_expired", await CodeAsync(response));
    }

    [Fact]
    public async Task Logout_EndsTheSession_SoTheSameAccessTokenIsRefusedNextRequest()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage login = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        AuthBody body = (await login.Content.ReadFromJsonAsync<AuthBody>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri(Me, UriKind.Relative))).StatusCode);

        HttpResponseMessage logout = await client.PostAsync(new Uri(Logout, UriKind.Relative), null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), c => c.StartsWith("masara_refresh=;", StringComparison.Ordinal));
        Assert.Equal("auth.session_expired", await CodeAsync(await client.GetAsync(new Uri(Me, UriKind.Relative))));
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(login))));
        Assert.Contains(await EventsAsync(), e => e.Type == "LoggedOut" && e.ActorUserId is not null);
    }

    [Fact]
    public async Task Logout_WithAnExpiredAccessToken_EndsTheSessionOfTheCookie()
    {
        using HttpClient client = factory.CreateClient();
        factory.Clock.Advance(TimeSpan.FromMinutes(-20));
        HttpResponseMessage login = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        AuthBody body = (await login.Content.ReadFromJsonAsync<AuthBody>())!;
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri(Me, UriKind.Relative))).StatusCode);

        HttpResponseMessage logout = await LogoutAsync(client, RefreshCookieOf(login));

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(logout.Headers.GetValues("Set-Cookie"), c => c.StartsWith("masara_refresh=;", StringComparison.Ordinal));
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(login))));
        EventRow signedOut = Assert.Single(await EventsAsync(), e => e.Type == "LoggedOut");
        Assert.Equal(body.User.Id, signedOut.ActorUserId);
        Assert.Equal(body.User.Id, signedOut.TargetUserId);
    }

    [Fact]
    public async Task Logout_WithTheCookieJustRotatedOut_EndsTheSession()
    {
        using HttpClient client = factory.CreateClient();
        string first = RefreshCookieOf(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword));
        // The browser never got this answer, so it still sends the first cookie.
        string second = RefreshCookieOf(await RefreshAsync(client, first));

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, first)).StatusCode);

        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, second)));
    }

    [Fact]
    public async Task Logout_AtTheSameMomentAsARefresh_EndsTheSession()
    {
        using HttpClient client = factory.CreateClient();
        for (int round = 0; round < 10; round++)
        {
            string cookie = RefreshCookieOf(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword));

            Task<HttpResponseMessage> refresh = RefreshAsync(client, cookie);
            Task<HttpResponseMessage> logout = LogoutAsync(client, cookie);
            await Task.WhenAll(refresh, logout);

            Assert.Equal(HttpStatusCode.NoContent, (await logout).StatusCode);
            Assert.Equal(0L, await ScalarAsync("select count(*) from identity.user_sessions where \"RevokedAt\" is null"));
        }
    }

    [Fact]
    public async Task Logout_WithTheTokenOfOneSessionAndTheCookieOfAnother_EndsThoseTwoOnly()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage firstTab = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        HttpResponseMessage secondTab = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        HttpResponseMessage phone = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        AuthBody body = (await firstTab.Content.ReadFromJsonAsync<AuthBody>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, RefreshCookieOf(secondTab))).StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(firstTab))));
        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(secondTab))));
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, RefreshCookieOf(phone))).StatusCode);
    }

    [Fact]
    public async Task Logout_WithATokenWhoseSessionEnded_StillEndsTheSessionOfTheCookie()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage firstTab = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        string cookie = RefreshCookieOf(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword));
        AuthBody body = (await firstTab.Content.ReadFromJsonAsync<AuthBody>())!;
        await LogoutAsync(client, RefreshCookieOf(firstTab));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, cookie)).StatusCode);

        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, cookie)));
    }

    [Fact]
    public async Task Logout_InABranchTheUserCannotWorkIn_EndsTheSession()
    {
        using HttpClient client = factory.CreateClient();
        HttpResponseMessage login = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        AuthBody body = (await login.Content.ReadFromJsonAsync<AuthBody>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        // The web app sends the active branch with every request, also after the user lost it.
        client.DefaultRequestHeaders.Add("X-Branch-Id", Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(Me, UriKind.Relative))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, RefreshCookieOf(login))).StatusCode);

        Assert.Equal("auth.session_expired", await CodeAsync(await RefreshAsync(client, RefreshCookieOf(login))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("unknown")]
    public async Task Logout_WithNothingToEnd_Succeeds_AndChangesNothing(string? cookie)
    {
        using HttpClient client = factory.CreateClient();
        string other = RefreshCookieOf(await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword));

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, cookie)).StatusCode);

        Assert.DoesNotContain("LoggedOut", await EventTypesAsync());
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, other)).StatusCode);
    }

    [Fact]
    public async Task Logout_SharesTheLimitOfTheRefresh_NotTheStrictOne()
    {
        using WebApplicationFactory<Program> limited = factory.WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:AuthSession:PermitLimit", "1")
            .UseSetting("RateLimiting:AuthRefresh:PermitLimit", "2"));
        using HttpClient client = limited.CreateClient();

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(client, null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await LogoutAsync(client, null)).StatusCode);
    }

    [Fact]
    public async Task SignIns_DoNotWriteAuditRows_ForCountersAndTimestamps()
    {
        using HttpClient client = factory.CreateClient();

        await LoginAsync(client, ApiFactory.AdminEmail, WrongPassword);
        await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(
            "select count(*) from shared.audit_logs where entity_name = 'ApplicationUser' and action = 2",
            connection);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task SessionCleanup_DeletesSessionsThatEndedMoreThan30DaysAgo()
    {
        using HttpClient client = factory.CreateClient();
        await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        factory.Clock.Advance(TimeSpan.FromDays(29));
        await RunJobAsync("identity.session-cleanup");
        Assert.Equal(1L, await ScalarAsync("select count(*) from identity.user_sessions"));

        // 12 h absolute lifetime + 30 days kept.
        factory.Clock.Advance(TimeSpan.FromDays(2));
        await RunJobAsync("identity.session-cleanup");
        Assert.Equal(0L, await ScalarAsync("select count(*) from identity.user_sessions"));
        Assert.Equal(1L, await ScalarAsync("select count(*) from identity.security_events where \"Type\" = 'LoginSucceeded'"));
    }

    [Fact]
    public async Task SignIn_IsRateLimitedPerClient()
    {
        using WebApplicationFactory<Program> limited = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:AuthLogin:PermitLimit", "2"));
        using HttpClient client = limited.CreateClient();

        await LoginAsync(client, "x@masara.test", WrongPassword);
        await LoginAsync(client, "x@masara.test", WrongPassword);
        HttpResponseMessage third = await LoginAsync(client, "x@masara.test", WrongPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.NotNull(third.Headers.RetryAfter);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync(new Uri(Login, UriKind.Relative), new { email, password });

    /// <summary>The cookie is Secure, so the test client (plain http) will not send it on its own.</summary>
    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken, int? idleSeconds = null) =>
        PostWithCookieAsync(client, Refresh, refreshToken, idleSeconds is null ? null : new { idleSeconds });

    private static async Task AssertEndsInAsync(HttpResponseMessage response, int minutes, bool activityExtends)
    {
        // As text, so that the caller can still read it.
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(minutes * 60, body.GetProperty("sessionEndsInSeconds").GetDouble(), tolerance: 30);
        Assert.Equal(activityExtends, body.GetProperty("activityExtendsSession").GetBoolean());
    }

    private static async Task SetIdleTimeoutAsync(HttpClient admin, int minutes) =>
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(
            TestApi.Url("/api/v1/configuration/settings/security.session.idleTimeoutMinutes/global"), new { value = minutes })).StatusCode);

    private static Task<HttpResponseMessage> LogoutAsync(HttpClient client, string? refreshToken) =>
        PostWithCookieAsync(client, Logout, refreshToken);

    private static async Task<HttpResponseMessage> PostWithCookieAsync(HttpClient client, string path, string? refreshToken, object? body = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(path, UriKind.Relative))
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        if (refreshToken is not null)
        {
            request.Headers.Add("Cookie", $"masara_refresh={refreshToken}");
        }

        return await client.SendAsync(request);
    }

    private static string RefreshCookieOf(HttpResponseMessage response)
    {
        string header = response.Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith("masara_refresh=", StringComparison.Ordinal));
        return header["masara_refresh=".Length..header.IndexOf(';', StringComparison.Ordinal)];
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await ProblemAsync(response)).GetProperty("code").GetString();

    private async Task RunJobAsync(string name)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IPeriodicJob job = scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == name);
        await job.RunAsync(CancellationToken.None);
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> EventTypesAsync() => [.. (await EventsAsync()).Select(e => e.Type)];

    private async Task<List<EventRow>> EventsAsync()
    {
        await using NpgsqlConnection connection = new(factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(
            """
            select "Type", "ActorUserId", "TargetUserId", "TargetEmail", "Details"->>'reason'
            from identity.security_events order by "OccurredAt", "Id"
            """,
            connection);
        List<EventRow> rows = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new EventRow(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.IsDBNull(2) ? null : reader.GetGuid(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return rows;
    }

    private sealed record EventRow(string Type, Guid? ActorUserId, Guid? TargetUserId, string? TargetEmail, string? Reason);

    private sealed record AuthBody(string AccessToken, DateTimeOffset ExpiresAt, MeBody User);

    private sealed record MeBody(Guid Id, string FullName, string Email, bool MustChangePassword);
}
