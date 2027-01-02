using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Email;

namespace Integration.Tests.Identity;

/// <summary>
/// B4 user administration with the BRD fixture: AC-002 (create, view, update, search), AC-008 (deactivate and
/// reactivate), BR-014 (a branch manager creates users only within their branch), invitations, temporary
/// passwords and change password.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class UserAdminTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Users = "/api/v1/identity/users";
    private const string NewPassword = "Fresh#2026-pass";

    private Guid riyadh;
    private Guid dammam;
    private Guid teacher;

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        riyadh = await factory.BranchIdAsync("RUH");
        dammam = await factory.BranchIdAsync("DMM");
        teacher = await factory.RoleIdAsync("teacher");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AC002_CreateViewUpdateAndSearch()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        HttpResponseMessage created = await CreateAsync(ahmed, "Noura Al-Shehri", "noura@masara.test", riyadh);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement body = await created.ReadAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, body.GetProperty("temporaryPassword").ValueKind);
        Guid id = body.GetProperty("user").GetProperty("id").GetGuid();
        Assert.True(body.GetProperty("user").GetProperty("invitationPending").GetBoolean());
        await factory.Emails.WaitForTokenAsync("noura@masara.test");
        Assert.Single(factory.Emails.Sent, m => m.To == "noura@masara.test");

        HttpResponseMessage read = await ahmed.GetAsync(TestApi.Url($"{Users}/{id}"));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        string etag = read.Headers.ETag!.Tag;

        HttpRequestMessage update = new(HttpMethod.Put, TestApi.Url($"{Users}/{id}"))
        {
            Content = JsonContent.Create(new { fullName = "Noura Al-Shehri", email = "noura.s@masara.test", phoneNumber = "0500000000", preferredLanguage = "en" }),
        };
        update.Headers.TryAddWithoutValidation("If-Match", etag);
        HttpResponseMessage updated = await ahmed.SendAsync(update);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("noura.s@masara.test", (await updated.ReadAsync<JsonElement>()).GetProperty("email").GetString());

        HttpRequestMessage stale = new(HttpMethod.Put, TestApi.Url($"{Users}/{id}"))
        {
            Content = JsonContent.Create(new { fullName = "Noura", email = "noura.s@masara.test" }),
        };
        stale.Headers.TryAddWithoutValidation("If-Match", etag);
        HttpResponseMessage conflict = await ahmed.SendAsync(stale);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("common.concurrency_conflict", await conflict.CodeAsync());

        JsonElement page = await (await ahmed.GetAsync(TestApi.Url($"{Users}?search=noura"))).ReadAsync<JsonElement>();
        JsonElement only = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(id, only.GetProperty("id").GetGuid());

        JsonElement inDammam = await (await ahmed.GetAsync(TestApi.Url($"{Users}?branchId={dammam}"))).ReadAsync<JsonElement>();
        Assert.DoesNotContain(inDammam.GetProperty("items").EnumerateArray(), u => u.GetProperty("id").GetGuid() == id);

        HttpResponseMessage history = await ahmed.GetAsync(TestApi.Url($"{Users}/{id}/history"));
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        JsonElement[] entries = [.. (await history.ReadAsync<JsonElement>()).GetProperty("items").EnumerateArray()];
        Assert.Contains(entries, e => e.GetProperty("entityName").GetString() == "ApplicationUser" && e.GetProperty("action").GetString() == "Update");
        Assert.Contains(entries, e => e.GetProperty("entityName").GetString() == "UserRoleAssignment");
    }

    [Fact]
    public async Task Invitation_SetsThePasswordOnce()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        await CreateAsync(ahmed, "Huda", "huda@masara.test", riyadh);
        string token = await factory.Emails.WaitForTokenAsync("huda@masara.test");

        using HttpClient anonymous = factory.CreateClient();
        HttpResponseMessage weak = await ResetAsync(anonymous, token, "short");
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(anonymous, token, NewPassword)).StatusCode);
        using HttpClient huda = await factory.SignInAsync("huda@masara.test", NewPassword);

        HttpResponseMessage again = await ResetAsync(anonymous, token, "Another#2026-pass");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("auth.reset_token_invalid", await again.CodeAsync());
    }

    /// <summary>The name follows the language of the email, as it does on a page.</summary>
    [Theory]
    [InlineData("ar", "Huda Example", "مرحبًا هدى،")]
    [InlineData("en", "Huda Example", "Hello Huda Example,")]
    [InlineData("en", null, "Hello هدى,")]
    [InlineData("en", "", "Hello هدى,")]
    public async Task ThePasswordEmail_GreetsByTheNameInItsLanguage(string language, string? nameEn, string greeting)
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid id = (await (await CreateAsync(ahmed, "هدى", "huda@masara.test", riyadh, sendInvitation: false)).ReadAsync<JsonElement>())
            .GetProperty("user").GetProperty("id").GetGuid();
        await factory.ExecuteAsync(
            "update identity.users set \"PreferredLanguage\" = @language, \"PasswordHash\" = null where \"Id\" = @id", ("language", language), ("id", id));
        if (nameEn is not null)
        {
            await factory.SetNameEnAsync("huda@masara.test", nameEn);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"{Users}/{id}/resend-invitation"), null)).StatusCode);

        await factory.Emails.WaitForTokenAsync("huda@masara.test");
        EmailMessage sent = Assert.Single(factory.Emails.Sent, m => m.To == "huda@masara.test");
        Assert.StartsWith(greeting, sent.TextBody, StringComparison.Ordinal);
        Assert.Contains($"<p>{greeting}</p>", WebUtility.HtmlDecode(sent.HtmlBody), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResendInvitation_RetiresTheEarlierLink()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        Guid id = (await (await CreateAsync(ahmed, "Reem", "reem@masara.test", riyadh)).ReadAsync<JsonElement>())
            .GetProperty("user").GetProperty("id").GetGuid();
        string first = await factory.Emails.WaitForTokenAsync("reem@masara.test");

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"{Users}/{id}/resend-invitation"), null)).StatusCode);
        string second = await factory.Emails.WaitForTokenAsync("reem@masara.test", expectedCount: 2);

        using HttpClient anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(anonymous, first, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(anonymous, second, NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.PostAsync(TestApi.Url($"{Users}/{id}/resend-invitation"), null)).StatusCode);
    }

    [Fact]
    public async Task TemporaryPassword_MustBeChangedBeforeAnythingElse()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        HttpResponseMessage created = await CreateAsync(ahmed, "Faisal", "faisal@masara.test", riyadh, sendInvitation: false);
        Assert.Equal("no-store", created.Headers.CacheControl?.ToString());
        string temporary = (await created.ReadAsync<JsonElement>()).GetProperty("temporaryPassword").GetString()!;
        Assert.DoesNotContain(factory.Emails.Sent, m => m.To == "faisal@masara.test");

        using HttpClient faisal = await factory.SignInAsync("faisal@masara.test", temporary);
        Assert.True((await (await faisal.GetAsync(TestApi.Url("/api/v1/identity/me"))).ReadAsync<JsonElement>())
            .GetProperty("mustChangePassword").GetBoolean());

        HttpResponseMessage gated = await faisal.GetAsync(TestApi.Url("/api/v1/identity/me/branches"));
        Assert.Equal(HttpStatusCode.Forbidden, gated.StatusCode);
        Assert.Equal("identity.auth.password_change_required", await gated.CodeAsync());

        HttpResponseMessage wrong = await ChangeAsync(faisal, "not-it", NewPassword);
        Assert.Equal("auth.current_password_invalid", await wrong.CodeAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await ChangeAsync(faisal, temporary, NewPassword)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await faisal.GetAsync(TestApi.Url("/api/v1/identity/me/branches"))).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_KeepsOnlyTheCurrentSession()
    {
        using HttpClient here = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        using HttpClient elsewhere = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);

        Assert.Equal(HttpStatusCode.NoContent, (await ChangeAsync(here, ApiFactory.DemoPassword, NewPassword)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        using HttpClient again = await factory.SignInAsync(ApiFactory.Mohamed, NewPassword);
    }

    [Fact]
    public async Task AC008_DeactivateEndsSessions_AndReactivateRestoresSignIn()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"{Users}/{mohamedId}/deactivate"), null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        HttpResponseMessage refused = await SignInRawAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Assert.Equal("auth.inactive", await refused.CodeAsync());

        JsonElement details = await (await ahmed.GetAsync(TestApi.Url($"{Users}/{mohamedId}"))).ReadAsync<JsonElement>();
        Assert.False(details.GetProperty("isActive").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"{Users}/{mohamedId}/activate"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInRawAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword)).StatusCode);

        Guid ahmedId = await factory.UserIdAsync(ApiFactory.Ahmed);
        HttpResponseMessage self = await ahmed.PostAsync(TestApi.Url($"{Users}/{ahmedId}/deactivate"), null);
        Assert.Equal("identity.users.cannot_deactivate_self", await self.CodeAsync());
    }

    [Fact]
    public async Task BR014_BranchManagerAdministersOnlyWithinTheirBranch()
    {
        using HttpClient sara = await factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, riyadh);

        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(sara, "Laila", "laila@masara.test", riyadh)).StatusCode);

        HttpResponseMessage elsewhere = await CreateAsync(sara, "Omar", "omar@masara.test", dammam);
        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
        Assert.Equal("identity.delegation.exceeds_scope", await elsewhere.CodeAsync());

        HttpResponseMessage unassigned = await sara.PostAsJsonAsync(TestApi.Url(Users),
            new { fullName = "Nobody", email = "nobody@masara.test", assignments = Array.Empty<object>() });
        Assert.Equal("identity.users.assignment_required", await unassigned.CodeAsync());

        // Mohamed also works in Dammam, so Sara may see him in Riyadh but not deactivate him.
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);
        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"{Users}/{mohamedId}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.PostAsync(TestApi.Url($"{Users}/{mohamedId}/deactivate"), null)).StatusCode);

        JsonElement page = await (await sara.GetAsync(TestApi.Url(Users))).ReadAsync<JsonElement>();
        Assert.DoesNotContain(page.GetProperty("items").EnumerateArray(), u => u.GetProperty("email").GetString() == ApiFactory.Ahmed);
    }

    [Fact]
    public async Task Email_IsUnique()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);

        HttpResponseMessage taken = await CreateAsync(ahmed, "Another Sara", ApiFactory.Sara.ToUpperInvariant(), riyadh);

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("identity.users.email_taken", await taken.CodeAsync());
    }

    [Fact]
    public async Task RevokeAccess_EndsEverySession()
    {
        using HttpClient ahmed = await factory.SignInAsync(ApiFactory.Ahmed, ApiFactory.DemoPassword);
        using HttpClient mohamed = await factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword);
        Guid mohamedId = await factory.UserIdAsync(ApiFactory.Mohamed);

        JsonElement sessions = await (await ahmed.GetAsync(TestApi.Url($"{Users}/{mohamedId}/sessions"))).ReadAsync<JsonElement>();
        Assert.Single(sessions.EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.PostAsync(TestApi.Url($"{Users}/{mohamedId}/revoke-access"), null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await mohamed.GetAsync(TestApi.Url("/api/v1/identity/me"))).StatusCode);
        Assert.Empty((await (await ahmed.GetAsync(TestApi.Url($"{Users}/{mohamedId}/sessions"))).ReadAsync<JsonElement>()).EnumerateArray());
    }

    private Task<HttpResponseMessage> CreateAsync(HttpClient client, string fullName, string email, Guid branchId, bool sendInvitation = true) =>
        client.PostAsJsonAsync(TestApi.Url(Users), new
        {
            fullName,
            email,
            preferredLanguage = "ar",
            assignments = new[] { new { roleId = teacher, branchId = (Guid?)branchId } },
            sendInvitation,
        });

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string token, string newPassword) =>
        client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/reset-password"), new { token, newPassword });

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string currentPassword, string newPassword) =>
        client.PostAsJsonAsync(TestApi.Url("/api/v1/identity/auth/change-password"), new { currentPassword, newPassword });

    private async Task<HttpResponseMessage> SignInRawAsync(string email, string password)
    {
        using HttpClient client = factory.CreateClient();
        return await client.PostAsJsonAsync(TestApi.Url(TestApi.Login), new { email, password });
    }
}
