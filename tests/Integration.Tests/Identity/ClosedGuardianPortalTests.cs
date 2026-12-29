using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Configuration;
using Integration.Tests.Conversations;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;

namespace Integration.Tests.Identity;

/// <summary>What is refused while the Guardian portal is closed, and what goes on. Khaled is only a guardian, of Salem; Huda is a Supervisor
/// of Salem's branch, and in some tests his guardian too. Layla, the Head Supervisor, closes and opens it. All values are made up.</summary>
public sealed class ClosedGuardianPortalTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string Auth = "/api/v1/identity/auth";
    private const string Me = "/api/v1/identity/me";
    private const string Notifications = "/api/v1/notifications/me";
    private const string KhaledPhone = "0505550601";
    private const string KhaledEmail = "khaled@parents.test";
    private const string Password = "Closed#2026-pass";

    [Fact]
    public async Task AGuardianWhoIsSignedIn_IsRefusedAtOnce_WithOneCode_AndGoesOnOnceItIsOpen()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        string[] pages =
        [
            $"{Me}", $"{Me}/branches", $"{Me}/permissions", Notifications, "/api/v1/configuration/settings/effective",
            "/api/v1/students/my-children", $"/api/v1/students/my-children/{w.Student}", $"/api/v1/diagnosis/my-children/{w.Student}/diagnosis",
            $"/api/v1/iep/my-children/{w.Student}/ieps", $"/api/v1/iep/my-children/{w.Student}/reports", $"{Conversations}/mine", $"{Conversations}/{question}",
            $"{Conversations}/live",
        ];

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        foreach (string page in pages)
        {
            await RefusedAsync(khaled, HttpMethod.Get, page);
        }

        await RefusedAsync(khaled, HttpMethod.Post, $"{Conversations}/{question}/messages", new { text = "هل من رد؟" });

        await OpenAgainAsync(w);
        foreach (string page in pages[..^1])
        {
            await SchoolWorld.SendAsync(khaled, HttpMethod.Get, page, null, HttpStatusCode.OK);
        }
    }

    /// <summary>A waiting appointment gives nothing and takes nothing: the guardian is still only a guardian.</summary>
    [Fact]
    public async Task AGuardianWhoWaitsToBeSupervisor_DoesWhatAGuardianMay_SeesNothingOfASupervisor_AndIsKeptOutLikeTheOthers()
    {
        using ConversationWorld w = await WorldAsync();
        HttpResponseMessage appointed = await AppointAsync(
            await w.AhmedAsync(), w.KhaledId, await Factory.RoleIdAsync(ConversationWorld.Supervisor), w.Riyadh);
        Assert.Equal(HttpStatusCode.Created, appointed.StatusCode);
        HttpClient khaled = await w.KhaledAsync();

        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        foreach (string page in new[]
        {
            Me, $"{Me}/branches", Notifications, "/api/v1/students/my-children", $"/api/v1/students/my-children/{w.Student}",
            $"/api/v1/diagnosis/my-children/{w.Student}/diagnosis", $"/api/v1/iep/my-children/{w.Student}/ieps", $"{Conversations}/{question}",
        })
        {
            await SchoolWorld.SendAsync(khaled, HttpMethod.Get, page, null, HttpStatusCode.OK);
        }

        JsonElement scope = await SchoolWorld.SendAsync(khaled, HttpMethod.Get, $"{Me}/special-education-scope", null, HttpStatusCode.OK);
        Assert.Empty(scope.GetProperty("supervisorBranches").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await khaled.GetAsync(TestApi.Url($"/api/v1/students/{w.Student}"))).StatusCode);

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await RefusedAsync(khaled, HttpMethod.Get, "/api/v1/students/my-children");
    }

    [Fact]
    public async Task ASignInAsAGuardian_IsRefusedWithTheSameCode_ByEmailAndByPhone()
    {
        using ConversationWorld w = await WorldAsync();
        await SetPasswordAsync(w.KhaledId);
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await SignInAsync("login", new { email = KhaledEmail, password = Password }, HttpStatusCode.Forbidden);
        await SignInAsync("login/phone", new { phone = KhaledPhone, password = Password }, HttpStatusCode.Forbidden);
        // No code is sent that could not be used, and the answer is the same for a number that nobody has.
        await SignInAsync("login/phone/code", new { phone = KhaledPhone }, HttpStatusCode.Forbidden);
        await SignInAsync("login/phone/code", new { phone = "0505559999" }, HttpStatusCode.Forbidden);

        // Only somebody who knows the password is told, as with a deactivated account.
        HttpResponseMessage wrong = await PostAsync("login", new { email = KhaledEmail, password = "Wrong#2026-pass" });
        Assert.Equal((HttpStatusCode.Unauthorized, "auth.invalid_credentials"), (wrong.StatusCode, await wrong.CodeAsync()));

        // The wrong password is the only attempt that is recorded: being refused by the closed portal is no attack.
        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.security_events where \"Type\" = 'LoginFailed' and \"TargetUserId\" = @user", ("user", w.KhaledId)));

        await OpenAgainAsync(w);
        await SignInAsync("login", new { email = KhaledEmail, password = Password }, HttpStatusCode.OK);
        await SignInAsync("login/phone", new { phone = KhaledPhone, password = Password }, HttpStatusCode.OK);
        await SignInAsync("login/phone/code", new { phone = KhaledPhone }, HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task ARefresh_IsRefusedWithTheSameCode_AndTheSessionIsKeptForWhenItIsOpen()
    {
        using ConversationWorld w = await WorldAsync();
        await SetPasswordAsync(w.KhaledId);
        // Keeps the refresh cookie, as a browser does.
        using HttpClient browser = Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        (await browser.PostAsJsonAsync(TestApi.Url($"{Auth}/login"), new { email = KhaledEmail, password = Password })).EnsureSuccessStatusCode();

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        HttpResponseMessage refused = await browser.PostAsync(TestApi.Url($"{Auth}/refresh"), null);
        Assert.Equal((HttpStatusCode.Forbidden, GuardianPortal.Closed), (refused.StatusCode, await refused.CodeAsync()));

        await OpenAgainAsync(w);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync(TestApi.Url($"{Auth}/refresh"), null)).StatusCode);
    }

    [Fact]
    public async Task AGuardianWhoIsKeptOut_SignsOutWithTheCookieAlone_AndNobodyIsSignedInOnceItIsOpen()
    {
        using ConversationWorld w = await WorldAsync();
        await SetPasswordAsync(w.KhaledId);
        using HttpClient browser = Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        (await browser.PostAsJsonAsync(TestApi.Url($"{Auth}/login"), new { email = KhaledEmail, password = Password })).EnsureSuccessStatusCode();
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        // What brings the browser to the closed page. There is no access token there any more.
        HttpResponseMessage refused = await browser.PostAsync(TestApi.Url($"{Auth}/refresh"), null);
        Assert.Equal((HttpStatusCode.Forbidden, GuardianPortal.Closed), (refused.StatusCode, await refused.CodeAsync()));
        using HttpRequestMessage logout = new(HttpMethod.Post, TestApi.Url($"{Auth}/logout"));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(logout)).StatusCode);
        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from identity.user_sessions where \"UserId\" = @user and \"RevokeReason\" is not null and \"RevokedBy\" = @user", ("user", w.KhaledId)));

        await OpenAgainAsync(w);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync(TestApi.Url($"{Auth}/refresh"), null)).StatusCode);
    }

    [Fact]
    public async Task AGuardian_StillSignsOut()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await SchoolWorld.SendAsync(khaled, HttpMethod.Post, $"{Auth}/logout", null, HttpStatusCode.NoContent);

        await OpenAgainAsync(w);
        await SchoolWorld.SendAsync(khaled, HttpMethod.Get, Me, null, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Staff_KeepWorking_AlsoAdministratorsWhoHoldThePermissionOfAGuardian()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await WriteAsync(await w.HudaAsync(), question, "سنرد عليكم قريبًا");
        Assert.NotEmpty(await BranchInboxAsync(await w.HudaAsync(), Riyadh));
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get, $"/api/v1/students/{w.Student}", null, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get, "/api/v1/students/my-children", null, HttpStatusCode.OK);
        using HttpClient sara = await Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Riyadh);
        await SchoolWorld.SendAsync(sara, HttpMethod.Get, Me, null, HttpStatusCode.OK);
    }

    [Fact]
    public async Task SomeoneWhoIsStaffAndAGuardian_KeepsTheStaffPortal_AndOnlyTheirGuardianPortalIsClosed()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        HttpClient huda = await w.HudaAsync();
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        foreach (string page in new[]
        {
            $"{Me}/branches?portal=guardian", $"{Me}/permissions?portal=guardian", "/api/v1/students/my-children", $"/api/v1/students/my-children/{w.Student}",
            $"/api/v1/diagnosis/my-children/{w.Student}/diagnosis", "/api/v1/diagnosis/my-children/parent-items-to-answer",
            $"/api/v1/iep/my-children/{w.Student}/ieps", "/api/v1/iep/my-children/reports/unopened", $"{Conversations}/mine",
        })
        {
            await RefusedAsync(huda, HttpMethod.Get, page);
        }

        foreach (string page in new[] { Me, $"{Me}/branches?portal=staff", $"{Me}/permissions?portal=staff", Notifications, $"{Conversations}/branches/{Riyadh}/inbox" })
        {
            await SchoolWorld.SendAsync(huda, HttpMethod.Get, page, null, HttpStatusCode.OK);
        }

        // Signed in again, too.
        using HttpClient again = await Factory.SignInAsync("huda@masara.test", NewPassword, Riyadh);
        await SchoolWorld.SendAsync(again, HttpMethod.Get, Me, null, HttpStatusCode.OK);
    }

    [Fact]
    public async Task InAConversationAboutTheirOwnChild_StaffAreStaffWhileItIsClosed_AndWithoutAPartInItGetNothing()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.CareTeamMemberId, link = new { relation = "Uncle", hasAccess = true } });
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await ReadConversationAsync(await w.CareTeamMemberAsync(), question);

        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await WriteAsync(await w.HudaAsync(), question, "رد المشرفة");
        await ReadConversationAsync(await w.CareTeamMemberAsync(), question, HttpStatusCode.NotFound);

        await OpenAgainAsync(w);
        JsonElement read = await ReadConversationAsync(await w.CareTeamMemberAsync(), question);
        Assert.Equal(["Guardian", "Supervisor"], Messages(read).Select(m => Text(m, "authorRole")));
    }

    [Fact]
    public async Task TheLiveConnectionOfAGuardian_Ends_AndThatOfStaffStays()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await SweepAsync();

        Assert.DoesNotContain(await khaled.EndAsync(), e => e.Name == "messagePosted");
        await WriteAsync(await w.OmarAsync(), question, "رد");
        await huda.SkipToAsync("messagePosted");
    }

    [Fact]
    public async Task ALiveConnection_TellsAGuardianNothingMore_AlsoBeforeTheHostLooks()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient omar = await ConnectAsync(await w.OmarAsync());

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await WriteAsync(await w.HudaAsync(), question, "رد");
        await omar.SkipToAsync("messagePosted");

        await SweepAsync();
        Assert.DoesNotContain(await khaled.EndAsync(), e => e.Name == "messagePosted");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhetherItIsClosed_IsAskedOnceInARequest_OnceInASweep_AndOnceForAChange_AndWithoutTheNotes(bool isClosed)
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient omar = await ConnectAsync(await w.OmarAsync());
        HttpClient hessa = await w.HessaAsync();
        HttpClient khaled = await w.KhaledAsync();
        await (isClosed ? GuardianPortal.CloseAsync(await w.LaylaAsync(), "ملاحظة", "Note") : GuardianPortal.OpenAsync(await w.LaylaAsync()));
        using QueryCounter configuration = new("ConfigurationDbContext");

        await khaled.GetAsync(TestApi.Url($"{Conversations}/{question}"));
        AssertAskedOnce();
        await SweepAsync();
        AssertAskedOnce();
        await WriteAsync(hessa, question, "رد");
        await huda.SkipToAsync("messagePosted");
        await omar.SkipToAsync("messagePosted");
        AssertAskedOnce();

        void AssertAskedOnce()
        {
            string asked = Assert.Single(configuration.Commands, c => c.Contains("guardian_portal_changes", StringComparison.Ordinal));
            Assert.DoesNotContain("Note", asked, StringComparison.Ordinal);
            configuration.Reset();
        }
    }

    [Fact]
    public async Task WhatGuardiansAreToldMeanwhile_IsThereOnceItIsOpen()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await WriteAsync(await w.HudaAsync(), question, "رد");
        await Factory.ProcessOutboxAsync();
        await RefusedAsync(await w.KhaledAsync(), HttpMethod.Get, Notifications);

        await OpenAgainAsync(w);
        Assert.Equal([false], await ReadAsync(await w.KhaledAsync(), question));
    }

    [Fact]
    public async Task OnlyWhatStaffWereToldAsGuardians_IsLeftOut_AndStaysUnread()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        await Factory.ProcessOutboxAsync();
        HttpClient huda = await w.HudaAsync();
        await SchoolWorld.SendAsync(huda, HttpMethod.Post, $"{Notifications}/read-all", null, HttpStatusCode.NoContent);

        // Khaled writes as a guardian, so Huda is told as a Supervisor. Omar writes as one, so she is told as a guardian. Both about her own child.
        Guid ofKhaled = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid ofOmar = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        await SchoolWorld.SendAsync(huda, HttpMethod.Post, $"{Notifications}/read-all", null, HttpStatusCode.NoContent);
        await WriteAsync(await w.KhaledAsync(), ofKhaled, "سؤال آخر");
        await WriteAsync(await w.OmarAsync(), ofOmar, "رد عمر");
        await Factory.ProcessOutboxAsync();
        await TellAsync(w.HudaId, NotificationTemplateKeys.ReferralSubmitted, $"/diagnosis/referrals/{Guid.NewGuid()}", w.Student);
        await TellAsync(w.HudaId, NotificationTemplateKeys.IepToRead, $"/my-children/{w.Student}/iep", w.Student, asGuardians: true);
        Assert.Equal(4, await UnreadAsync(huda));

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        Assert.Equal(2, await UnreadAsync(huda));
        JsonElement asStaff = Assert.Single(await ToldAsync(huda), n => Text(n, "link") == $"/conversations/{ofKhaled}" && !IsSet(n, "readAt"));
        // It leads to the conversation where they are: the other portal cannot be opened.
        Assert.Equal("staff", Text(asStaff, "portal"));
        Assert.DoesNotContain(await ToldAsync(huda), n => Text(n, "link") == $"/conversations/{ofOmar}" && !IsSet(n, "readAt"));

        await SchoolWorld.SendAsync(huda, HttpMethod.Post, $"{Notifications}/read-all", null, HttpStatusCode.NoContent);
        await OpenAgainAsync(w);
        Assert.Equal(2, await UnreadAsync(huda));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewsWhileItIsClosed_ReachesAGuardianWhoTakesPartAsStaff_AsStaff(bool isSupervisor)
    {
        using ConversationWorld w = await WorldAsync();
        (Guid staff, HttpClient client) = isSupervisor ? (w.HudaId, await w.HudaAsync()) : (w.CareTeamMemberId, await w.CareTeamMemberAsync());
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = staff, link = new { relation = "Aunt", hasAccess = true } });
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.OmarAsync(), id, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();
        await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Notifications}/read-all", null, HttpStatusCode.NoContent);

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        // Neither is on the side of the author: a Supervisor is told of what a member writes, and a member of what a Supervisor writes.
        await WriteAsync(isSupervisor ? await w.CareTeamMemberAsync() : await w.OmarAsync(), id, "رسالة جديدة");
        await Factory.ProcessOutboxAsync();
        JsonElement told = Assert.Single(await ToldAsync(client), n => !IsSet(n, "readAt"));
        Assert.Equal(($"/conversations/{id}", "staff"), (Text(told, "link"), Text(told, "portal")));

        // Who is only a guardian is told as one, and nobody is told twice.
        Assert.Equal(1L, await Factory.ScalarAsync<long>(
            "select count(*) from notifications.notifications where \"UserId\" = @user and \"IsForGuardian\" and \"TemplateKey\" = 'conversations.message_posted'",
            ("user", w.KhaledId)));
        await OpenAgainAsync(w);
        Assert.Single(await ToldAsync(client), n => !IsSet(n, "readAt"));
    }

    [Fact]
    public async Task MessagesFromBeforeItWasKept_AreLeftOutForGuardians_AndStayForOtherStaff()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        await Factory.ProcessOutboxAsync();
        // As the migration left them.
        await Factory.ExecuteAsync("update notifications.notifications set \"IsForGuardian\" = true where \"TemplateKey\" = 'conversations.message_posted'");
        Assert.Single(await ToldAsync(await w.HudaAsync()));

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        Assert.Empty(await ToldAsync(await w.HudaAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));
    }

    [Fact]
    public async Task NoStudentGuardianOrAccount_Changes()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        string[] before = await StateAsync();

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        Assert.Equal(before, await StateAsync());

        await OpenAgainAsync(w);
        Assert.Equal(before, await StateAsync());

        async Task<string[]> StateAsync()
        {
            List<string> state = [];
            foreach (string url in new[]
            {
                $"/api/v1/students/{w.Student}", $"/api/v1/students/{w.Student}/parents", $"/api/v1/identity/users/{w.KhaledId}",
                $"/api/v1/identity/users/{w.KhaledId}/access",
            })
            {
                state.Add((await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, url, null, HttpStatusCode.OK)).GetRawText());
            }

            return [.. state];
        }
    }

    private static async Task OpenAgainAsync(ConversationWorld w) => await GuardianPortal.OpenAsync(await w.LaylaAsync());

    private static async Task RefusedAsync(HttpClient client, HttpMethod method, string url, object? body = null) =>
        Assert.Equal(GuardianPortal.Closed, Text(await SchoolWorld.SendAsync(client, method, url, body, HttpStatusCode.Forbidden), "code"));

    private async Task<HttpResponseMessage> PostAsync(string action, object body)
    {
        using HttpClient client = Factory.CreateClient();
        return await client.PostAsJsonAsync(TestApi.Url($"{Auth}/{action}"), body);
    }

    private async Task SignInAsync(string action, object body, HttpStatusCode expected)
    {
        HttpResponseMessage answer = await PostAsync(action, body);
        Assert.Equal(expected, answer.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            Assert.Equal(GuardianPortal.Closed, await answer.CodeAsync());
        }
    }

    private static async Task MakeHudaAGuardianAsync(ConversationWorld w) =>
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });

    /// <summary>Gives Khaled a password of his own, in place of one that an administrator made.</summary>
    private async Task SetPasswordAsync(Guid userId)
    {
        using HttpClient ahmed = await AhmedAsync();
        string temporary = Text(await SchoolWorld.SendAsync(
            ahmed, HttpMethod.Post, $"/api/v1/identity/users/{userId}/reset-password", new { sendLink = false }, HttpStatusCode.OK), "temporaryPassword")!;
        using HttpClient khaled = await Factory.SignInAsync(KhaledEmail, temporary);
        (await khaled.PostAsJsonAsync(TestApi.Url($"{Auth}/change-password"), new { currentPassword = temporary, newPassword = Password })).EnsureSuccessStatusCode();
    }

    private async Task TellAsync(Guid userId, string templateKey, string link, Guid studentId, bool asGuardians = false)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationSender>()
            .SendInAppAsync([userId], templateKey, new Dictionary<string, string>(), studentId, link, asGuardians: asGuardians);
    }
}
