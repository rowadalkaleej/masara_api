using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Identity;

/// <summary>B5: forgot password without enumeration, admin reset, my profile and image, my sessions.</summary>
[Collection(ApiCollection.Name)]
public sealed class SelfServiceTests(ApiFactory factory) : IAsyncLifetime
{
    private const string NewPassword = "Fresh#2026-pass";

    private static readonly TimeSpan ForgotCooldown = TimeSpan.FromMinutes(2);

    internal static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89,
    ];

    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ForgotPassword_AnswersTheSame_ForKnownAndUnknownEmails()
    {
        using HttpClient anonymous = factory.CreateClient();

        HttpResponseMessage known = await ForgotAsync(anonymous, ApiFactory.Mohamed);
        HttpResponseMessage unknown = await ForgotAsync(anonymous, "nobody@masara.test");

        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());

        await factory.Emails.WaitForTokenAsync(ApiFactory.Mohamed);
        Assert.DoesNotContain(factory.Emails.Sent, m => m.To == "nobody@masara.test");
        Assert.Equal(2L, await factory.ScalarAsync<long>(
            "select count(*) from identity.security_events where \"Type\" = 'PasswordResetRequested'"));
    }

    [Fact]
    public async Task ForgotPassword_LinkIsSingleUse_ExpiresAndEndsSessions()
    {
        using HttpClient before = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        using HttpClient anonymous = factory.CreateClient();

        await ForgotAsync(anonymous, ApiFactory.Mohamed);
        string token = await factory.Emails.WaitForTokenAsync(ApiFactory.Mohamed);

        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(anonymous, token, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await before.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        Assert.Equal("auth.reset_token_invalid", await (await ResetAsync(anonymous, token, "Other#2026-pass")).CodeAsync());
        using HttpClient after = await factory.SignInAsync(ApiFactory.Mohamed, NewPassword);

        // A second link, used after 30 minutes, no longer works.
        factory.Clock.Advance(ForgotCooldown);
        await ForgotAsync(anonymous, ApiFactory.Mohamed);
        string late = await factory.Emails.WaitForTokenAsync(ApiFactory.Mohamed, expectedCount: 2);
        factory.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal("auth.reset_token_invalid", await (await ResetAsync(anonymous, late, "Other#2026-pass")).CodeAsync());
    }

    [Fact]
    public async Task ForgotPassword_IsNotSentTwiceWithinAMinute()
    {
        using HttpClient anonymous = factory.CreateClient();

        await ForgotAsync(anonymous, ApiFactory.Sara);
        await ForgotAsync(anonymous, ApiFactory.Sara);
        await factory.Emails.WaitForTokenAsync(ApiFactory.Sara);
        await Task.Delay(200);

        Assert.Single(factory.Emails.Sent, m => m.To == ApiFactory.Sara);
    }

    [Fact]
    public async Task AdminReset_WithTemporaryPassword_EndsSessionsAndForcesAChange()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);

        HttpResponseMessage reset = await ahmed.PostAsJsonAsync(
            TestApi.Url($"/api/v1/identity/users/{mohamedId}/reset-password"), new { sendLink = false });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        string temporary = (await reset.ReadAsync<JsonElement>()).GetProperty("temporaryPassword").GetString()!;

        Assert.Equal(HttpStatusCode.Unauthorized, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        using HttpClient again = await factory.SignInAsync(ApiFactory.Mohamed, temporary);
        Assert.Equal("identity.auth.password_change_required", await (await again.GetAsync(TestApi.Url("/api/v1/identity/me/sessions"))).CodeAsync());
        Assert.Equal(1L, await factory.ScalarAsync<long>(
            "select count(*) from identity.security_events where \"Type\" = 'PasswordResetByAdmin'"));
    }

    [Fact]
    public async Task AdminReset_WithALink_EmailsIt()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid saraId = await factory.UserIdAsync(ApiFactory.Sara);

        HttpResponseMessage reset = await ahmed.PostAsync(TestApi.Url($"/api/v1/identity/users/{saraId}/reset-password"), null);

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await reset.ReadAsync<JsonElement>()).GetProperty("temporaryPassword").ValueKind);
        string token = await factory.Emails.WaitForTokenAsync(ApiFactory.Sara);
        using HttpClient anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(anonymous, token, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task MyProfile_UpdatesNamePhoneAndLanguage()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        HttpResponseMessage updated = await sara.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me"),
            new { fullName = "Sara Q.", phoneNumber = "0555555555", preferredLanguage = "en" });

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        JsonElement me = await (await sara.GetAsync(TestApi.Url("/api/v1/identity/me"))).ReadAsync<JsonElement>();
        Assert.Equal("Sara Q.", me.GetProperty("fullName").GetString());
        Assert.Equal("en", me.GetProperty("preferredLanguage").GetString());

        HttpResponseMessage invalid = await sara.PutAsJsonAsync(TestApi.Url("/api/v1/identity/me"), new { fullName = "", preferredLanguage = "fr" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task MyImage_AcceptsImagesOnly_AndCanBeRemoved()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        HttpResponseMessage script = await UploadAsync(sara, "<script>alert(1)</script>"u8.ToArray(), "avatar.png");
        Assert.Equal("identity.me.image_type", await script.CodeAsync());

        HttpResponseMessage huge = await UploadAsync(sara, [.. Png, .. new byte[2 * 1024 * 1024 + 1]], "big.png");
        Assert.Equal("identity.me.image_too_large", await huge.CodeAsync());

        HttpResponseMessage stored = await UploadAsync(sara, Png, "avatar.png");
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.True((await stored.ReadAsync<JsonElement>()).GetProperty("hasProfileImage").GetBoolean());

        HttpResponseMessage image = await sara.GetAsync(TestApi.Url("/api/v1/identity/me/image"));
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await image.Content.ReadAsByteArrayAsync());

        Assert.False((await (await sara.DeleteAsync(TestApi.Url("/api/v1/identity/me/image"))).ReadAsync<JsonElement>())
            .GetProperty("hasProfileImage").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url("/api/v1/identity/me/image"))).StatusCode);
    }

    [Fact]
    public async Task ReplacingMyImage_DeletesTheOldFile_OnlyAfterTheNewOneIsSaved()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);
        string root = Path.Combine(Path.GetTempPath(), "masara-integration-files");

        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(sara, Png, "first.png")).StatusCode);
        string first = await ImageKeyAsync();
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(sara, Png, "second.png")).StatusCode);
        string second = await ImageKeyAsync();

        Assert.NotEqual(first, second);
        Assert.False(File.Exists(Path.Combine(root, first)));
        Assert.True(File.Exists(Path.Combine(root, second)));

        Task<string> ImageKeyAsync() => factory.ScalarAsync<string>(
            "select \"ProfileImageKey\" from identity.users where \"NormalizedEmail\" = @email",
            ("email", ApiFactory.Sara.ToUpperInvariant()));
    }

    [Fact]
    public async Task MySessions_FlagsTheCurrentOne_AndEndsAnother()
    {
        using HttpClient laptop = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);
        using HttpClient phone = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword);

        JsonElement[] sessions = [.. (await (await laptop.GetAsync(TestApi.Url("/api/v1/identity/me/sessions"))).ReadAsync<JsonElement>()).EnumerateArray()];
        Assert.Equal(2, sessions.Length);
        JsonElement other = Assert.Single(sessions, s => !s.GetProperty("isCurrent").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent,
            (await laptop.DeleteAsync(TestApi.Url($"/api/v1/identity/me/sessions/{other.GetProperty("id").GetGuid()}"))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await laptop.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);

        // Someone else's session is not found, never revealed.
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid laptopSession = Assert.Single(
            (await (await laptop.GetAsync(TestApi.Url("/api/v1/identity/me/sessions"))).ReadAsync<JsonElement>()).EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await mohamed.DeleteAsync(TestApi.Url($"/api/v1/identity/me/sessions/{laptopSession}"))).StatusCode);
    }

    [Fact]
    public async Task TokenCleanup_DeletesSpentAndExpiredLinks()
    {
        using HttpClient anonymous = factory.CreateClient();
        await ForgotAsync(anonymous, ApiFactory.Mohamed);
        await factory.Emails.WaitForTokenAsync(ApiFactory.Mohamed);
        Assert.Equal(1L, await factory.ScalarAsync<long>("select count(*) from identity.password_reset_tokens"));

        factory.Clock.Advance(TimeSpan.FromDays(2));
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetServices<IPeriodicJob>().Single(j => j.Name == "identity.password-token-cleanup").RunAsync(CancellationToken.None);
        }

        Assert.Equal(0L, await factory.ScalarAsync<long>("select count(*) from identity.password_reset_tokens"));
    }

    private static Task<HttpResponseMessage> ForgotAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/forgot-password"), new { email });

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string token, string newPassword) =>
        client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword });

    internal static Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content, string fileName)
    {
        MultipartFormDataContent form = [];
        ByteArrayContent file = new(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", fileName);
        return client.PostAsync(TestApi.Url("/api/v1/identity/me/image"), form);
    }
}
