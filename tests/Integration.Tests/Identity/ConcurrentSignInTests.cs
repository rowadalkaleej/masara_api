using System.Net;
using System.Net.Http.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;
using Npgsql;

namespace Integration.Tests.Identity;

/// <summary>Sign-ins to one account at the same moment, for example from two tabs or two devices (BR-IAM-002): the right
/// password always signs in, and the lockout counts every wrong one. Nor does a sign-in stop a deactivation or a new password.
/// All values are made up.</summary>
public sealed class ConcurrentSignInTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Auth = "/api/v1/identity/auth";
    private const string WrongPassword = "Wrong#2026-pass";
    private const string OtherPassword = "Other#2026-pass";
    private const string Mona = "mona@masara.test";

    [Fact]
    public async Task SignIns_AtTheSameMoment_WithTheRightPassword_AllSucceed()
    {
        using HttpClient client = Factory.CreateClient();
        List<string> answers = [];

        // Several times, as the requests do not meet in the database at the same point each time.
        for (int round = 0; round < 5; round++)
        {
            HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => LoginAsync(client, ApiFactory.AdminPassword)));
            answers.Add(string.Join(", ", await AnswersAsync(responses)));
        }

        Assert.All(answers, a => Assert.Equal("200, 200, 200, 200", a));
    }

    [Fact]
    public async Task WrongPasswords_AtTheSameMoment_AreEachCounted_AndLockTheAccount()
    {
        using HttpClient client = Factory.CreateClient();
        Guid admin = await Factory.UserIdAsync(ApiFactory.AdminEmail);

        // The limit is five: the fifth locks the account, and the sixth and seventh find it locked.
        HttpResponseMessage[] responses = await SendTogetherAsync(admin, 7, () => LoginAsync(client, WrongPassword));

        string[] answers = await AnswersAsync(responses);
        Assert.Equal(
            [.. Enumerable.Repeat("401 auth.invalid_credentials", 4), .. Enumerable.Repeat("401 auth.locked_out", 3)],
            answers.Order(StringComparer.Ordinal));
        Assert.Equal(5L, await EventsAsync("LoginFailed", "bad_password"));
        Assert.Equal(2L, await EventsAsync("LoginFailed", "locked_out"));
        Assert.Equal(1L, await EventsAsync("AccountLockedOut", null));
    }

    [Fact]
    public async Task SignInsByPhone_AtTheSameMoment_AllSucceed_WithThePasswordAndWithACode()
    {
        const string phone = "0580000077";
        const string email = "g1500000077@parents.test";
        using HttpClient sara = await SaraAsync();
        await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, await StudentFileTests.SaudiAsync(sara), "1500000077");
        using HttpClient client = Factory.CreateClient();
        string token = await Factory.Emails.WaitForTokenAsync(email);
        await client.PostAsJsonAsync(TestApi.Url($"{Auth}/reset-password"), new { token, newPassword = NewPassword });
        await client.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/code"), new { phone });
        string code = await Factory.Console.WaitForCodeAsync("77");

        // A code signs in once, so only one of the three carries it.
        int sent = 0;
        HttpResponseMessage[] responses = await SendTogetherAsync(await Factory.UserIdAsync(email), 3, () => ++sent == 1
            ? client.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone/verify"), new { phone, code })
            : client.PostAsJsonAsync(TestApi.Url($"{Auth}/login/phone"), new { phone, password = NewPassword }));

        Assert.Equal(["200", "200", "200"], await AnswersAsync(responses));
    }

    [Theory]
    [InlineData("deactivate")]
    [InlineData("change")]
    [InlineData("link")]
    [InlineData("temporary")]
    public async Task AChangeOfTheAccount_ThatMeetsASignIn_IsNotRefused_AndTheOldSessionsEnd(string change)
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mona = await CreateUserAsync(ahmed, "mona", "teacher", Riyadh);
        using HttpClient hers = await SignInNewUserAsync("mona");
        using HttpClient client = Factory.CreateClient();
        string link = change == "link" ? await LinkAsync(client) : string.Empty;

        // The sign-in is the first to get the user, so the change always meets a row that was saved since.
        HttpResponseMessage[] responses = await SendTogetherAsync(mona,
            () => LoginAsync(client, NewPassword, Mona),
            () => change switch
            {
                "deactivate" => DeactivateAsync(ahmed, mona),
                "change" => ChangePasswordAsync(hers),
                "link" => ResetAsync(client, link, OtherPassword),
                _ => ahmed.PostAsJsonAsync(TestApi.Url($"/api/v1/identity/users/{mona}/reset-password"), new { sendLink = false }),
            });

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.True(responses[1].IsSuccessStatusCode, await responses[1].Content.ReadAsStringAsync());
        // Only the session that changed its own password goes on; the one that the sign-in just started does not.
        Assert.Equal(change == "change" ? 1L : 0L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.user_sessions where \"UserId\" = @user and \"RevokedAt\" is null", ("user", mona)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, NewPassword, Mona)).StatusCode);
    }

    [Fact]
    public async Task AResetLink_UsedTwiceAtTheSameMoment_WorksOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mona = await CreateUserAsync(ahmed, "mona", "teacher", Riyadh);
        using HttpClient client = Factory.CreateClient();
        string link = await LinkAsync(client);

        HttpResponseMessage[] responses = await SendTogetherAsync(mona,
            () => ResetAsync(client, link, NewPassword),
            () => ResetAsync(client, link, OtherPassword));

        Assert.True(responses[0].IsSuccessStatusCode, await responses[0].Content.ReadAsStringAsync());
        Assert.False(responses[1].IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, NewPassword, Mona)).StatusCode);
    }

    [Fact]
    public async Task APasswordChange_ThatMeetsADeactivation_IsRefused()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mona = await CreateUserAsync(ahmed, "mona", "teacher", Riyadh);
        using HttpClient hers = await SignInNewUserAsync("mona");

        HttpResponseMessage[] responses = await SendTogetherAsync(mona, () => DeactivateAsync(ahmed, mona), () => ChangePasswordAsync(hers));

        Assert.True(responses[0].IsSuccessStatusCode, await responses[0].Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, responses[1].StatusCode);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string password, string email = ApiFactory.AdminEmail) =>
        client.PostAsJsonAsync(TestApi.Url(TestApi.Login), new { email, password });

    private static Task<HttpResponseMessage> DeactivateAsync(HttpClient client, Guid user) =>
        client.PostAsync(TestApi.Url($"/api/v1/identity/users/{user}/deactivate"), null);

    private static Task<HttpResponseMessage> ChangePasswordAsync(HttpClient client) =>
        client.PostAsJsonAsync(TestApi.Url($"{Auth}/change-password"), new { currentPassword = NewPassword, newPassword = OtherPassword });

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string token, string newPassword) =>
        client.PostAsJsonAsync(TestApi.Url($"{Auth}/reset-password"), new { token, newPassword });

    /// <summary>The token of a new "forgot password" link for Mona.</summary>
    private async Task<string> LinkAsync(HttpClient client)
    {
        await client.PostAsJsonAsync(TestApi.Url($"{Auth}/forgot-password"), new { email = Mona });
        return await Factory.Emails.WaitForTokenAsync(Mona);
    }

    /// <summary>The status, with the problem's code when it is refused.</summary>
    private static Task<string[]> AnswersAsync(IEnumerable<HttpResponseMessage> responses) =>
        Task.WhenAll(responses.Select(async r =>
            r.StatusCode == HttpStatusCode.OK ? "200" : $"{(int)r.StatusCode} {await r.CodeAsync()}"));

    private Task<long> EventsAsync(string type, string? reason) => Factory.ScalarAsync<long>(
        "select count(*) from identity.security_events where \"Type\" = @type and coalesce(\"Details\"->>'reason', '') = @reason",
        ("type", type), ("reason", reason ?? string.Empty));

    private Task<HttpResponseMessage[]> SendTogetherAsync(Guid user, int count, Func<Task<HttpResponseMessage>> send) =>
        SendTogetherAsync(user, [.. Enumerable.Repeat(send, count)]);

    /// <summary>Sends the requests while the user is locked by someone else, each once those before it wait, and then lets them
    /// all go: they get the user in that order.</summary>
    private async Task<HttpResponseMessage[]> SendTogetherAsync(Guid user, params Func<Task<HttpResponseMessage>>[] requests)
    {
        await using NpgsqlConnection connection = new(Factory.ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlTransaction holder = await connection.BeginTransactionAsync();
        await using (NpgsqlCommand hold = new("select 1 from identity.users where \"Id\" = @id for update", connection, holder))
        {
            hold.Parameters.AddWithValue("id", user);
            await hold.ExecuteNonQueryAsync();
        }

        List<Task<HttpResponseMessage>> sending = [];
        foreach (Func<Task<HttpResponseMessage>> send in requests)
        {
            sending.Add(send());
            for (int i = 0; await Factory.ScalarAsync<long>(
                "select count(*) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock'") < sending.Count; i++)
            {
                Assert.True(i < 200, "The requests did not wait for the user.");
                await Task.Delay(50);
            }
        }

        await holder.CommitAsync();
        return await Task.WhenAll(sending);
    }
}
