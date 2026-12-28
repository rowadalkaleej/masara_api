using System.Net;
using System.Text.Json;
using Integration.Tests.Conversations;
using Integration.Tests.Students;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;

namespace Integration.Tests.Configuration;

/// <summary>SMS and email while the Guardian portal is closed. Khaled is a guardian of Salem, whose phone ends in 01; Huda is a Supervisor of
/// Salem's branch, and in some tests his guardian too. All values are made up.</summary>
public sealed class ClosedPortalMessageTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private const string Deliveries = "/api/v1/notifications/deliveries";
    private const string Skipped = "PortalClosed";

    [Fact]
    public async Task WhatAGuardianIsToldWhileItIsClosed_IsInTheAppOnly_AndNeverSentLater()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = await QuestionAsync(w);

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await WriteAsync(await w.HudaAsync(), question, "رد");
        await Factory.ProcessOutboxAsync();

        Assert.Empty(SmsTo(ConversationWorld.KhaledPhoneEnd));
        JsonElement skipped = Assert.Single(await DeliveriesAsync(w, w.KhaledId, MessagePosted));
        Assert.Equal((Skipped, 0), (Text(skipped, "status"), skipped.GetProperty("attempts").GetInt32()));
        Assert.False(IsSet(skipped, "lastError"));

        // Trying it again by hand sends nothing, neither now nor once it is open.
        Assert.Equal(Skipped, Text(await RetryAsync(w, skipped), "status"));
        await GuardianPortal.OpenAsync(await w.LaylaAsync());
        await Factory.ProcessOutboxAsync();
        Assert.Equal(Skipped, Text(await RetryAsync(w, skipped), "status"));
        Assert.Empty(SmsTo(ConversationWorld.KhaledPhoneEnd));
        Assert.Equal([false], await ReadAsync(await w.KhaledAsync(), question));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheMomentOfSendingCounts_AndNotWhenItWasQueued(bool closesBeforeItIsSent)
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = await QuestionAsync(w);
        HttpClient layla = await w.LaylaAsync();

        if (!closesBeforeItIsSent)
        {
            await GuardianPortal.CloseAsync(layla);
        }

        await WriteAsync(await w.HudaAsync(), question, "رد");
        await (closesBeforeItIsSent ? GuardianPortal.CloseAsync(layla) : GuardianPortal.OpenAsync(layla));
        await Factory.ProcessOutboxAsync();

        Assert.Equal(closesBeforeItIsSent ? 0 : 1, SmsTo(ConversationWorld.KhaledPhoneEnd).Length);
        Assert.Equal(closesBeforeItIsSent ? Skipped : "Sent", Text(Assert.Single(await DeliveriesAsync(w, w.KhaledId, MessagePosted)), "status"));
    }

    [Fact]
    public async Task SomeoneWhoIsStaffAndAGuardian_StillGetsWhatTheyAreSentAsStaff()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        // Staff need no phone, and have an email.
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Put, "/api/v1/configuration/settings/notifications.primaryChannel/global", new { value = "Email" },
            HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await SendAsync(s => s.SendAsync([w.HudaId], NotificationTemplateKeys.ConversationOverdue, Data, w.Student, "/conversations/inbox"));
        await SendAsync(s => s.SendAsync([w.HudaId], NotificationTemplateKeys.IepReportPublished, Data, w.Student, "/my-children", asGuardians: true));

        Assert.Equal("Sent", Text(Assert.Single(await DeliveriesAsync(w, w.HudaId, NotificationTemplateKeys.ConversationOverdue)), "status"));
        Assert.Equal(Skipped, Text(Assert.Single(await DeliveriesAsync(w, w.HudaId, NotificationTemplateKeys.IepReportPublished)), "status"));
    }

    [Fact]
    public async Task AFailedOne_ThatIsTriedAgainByHandWhileItIsClosed_IsSkippedToo()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = await QuestionAsync(w);
        await WriteAsync(await w.HudaAsync(), question, "رد");
        await Factory.ProcessOutboxAsync();
        await Factory.ExecuteAsync("update notifications.deliveries set \"Status\" = 3, \"LastError\" = 'x', \"SentAt\" = null where \"Channel\" <> 1");
        Factory.Console.Clear();
        JsonElement failed = Assert.Single(await DeliveriesAsync(w, w.KhaledId, MessagePosted));
        Assert.Equal("Failed", Text(failed, "status"));

        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        JsonElement tried = await RetryAsync(w, failed);
        Assert.Equal(Skipped, Text(tried, "status"));
        Assert.False(IsSet(tried, "lastError"));
        Assert.Empty(SmsTo(ConversationWorld.KhaledPhoneEnd));
    }

    [Fact]
    public async Task ASkippedLink_IsNotTheOneOfTheDay()
    {
        using ConversationWorld w = await WorldAsync();
        await QuestionAsync(w);
        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await TellNewsAsync();
        await TellNewsAsync();
        Assert.Single(await DeliveriesAsync(w, w.KhaledId, NotificationTemplateKeys.IepNewsToRead));
        Assert.Empty(SmsTo(ConversationWorld.KhaledPhoneEnd));

        await GuardianPortal.OpenAsync(await w.LaylaAsync());
        await TellNewsAsync();
        await TellNewsAsync();
        Assert.Single(SmsTo(ConversationWorld.KhaledPhoneEnd));

        Task TellNewsAsync() => SendAsync(s => s.SendNewlyShownAsync(
            [w.KhaledId], NotificationTemplateKeys.IepNewsToRead, Data, w.Student, Riyadh, $"/my-children/{w.Student}/iep", unlessUnread: true));
    }

    [Fact]
    public async Task TheLinkForThePassword_StillGoesOut_AndTheWelcomeBesideItDoesNot()
    {
        using ConversationWorld w = await WorldAsync();
        await QuestionAsync(w);
        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        Factory.Emails.Clear();

        await SchoolWorld.SendAsync(
            await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/identity/users/{w.KhaledId}/reset-password", new { sendLink = true }, HttpStatusCode.OK);
        Assert.NotEmpty(await Factory.Emails.WaitForTokenAsync("khaled@parents.test"));

        Guid invited = (await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new
        {
            parent = FamilyTests.Father("1000000609", "0505550609", "new@parents.test"),
            link = new { relation = "Father", hasAccess = true },
        })).GetProperty("userId").GetGuid();
        await Factory.ProcessOutboxAsync();
        Assert.NotEmpty(await Factory.Emails.WaitForTokenAsync("new@parents.test"));
        Assert.Empty(SmsTo("09"));
        Assert.Equal(Skipped, Text(Assert.Single(await DeliveriesAsync(w, invited, NotificationTemplateKeys.ParentInvited)), "status"));
    }

    [Fact]
    public async Task TheCodeWithWhichStaffChangeAnIdNumber_StillGoesOut()
    {
        using ConversationWorld w = await WorldAsync();
        await QuestionAsync(w);
        await GuardianPortal.CloseAsync(await w.LaylaAsync());

        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/students/{w.Student}/id-number/code", null, HttpStatusCode.OK);
        Assert.NotEmpty(await Factory.Console.WaitForCodeAsync(ConversationWorld.KhaledPhoneEnd));
    }

    private static Dictionary<string, string> Data => new() { ["studentAr"] = "سالم", ["studentEn"] = "Salem", ["title"] = "الواجبات" };

    /// <summary>A question of Khaled, with everything sent that was to send before.</summary>
    private async Task<Guid> QuestionAsync(ConversationWorld w)
    {
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Factory.Console.Clear();
        return question;
    }

    private string[] SmsTo(string phoneEnd) =>
        [.. Factory.Console.Lines.Where(l => l.Contains("Sms to ", StringComparison.Ordinal) && l.Contains(phoneEnd + " |", StringComparison.Ordinal))];

    /// <summary>From the delivery log, as an administrator reads it.</summary>
    private static async Task<JsonElement[]> DeliveriesAsync(ConversationWorld w, Guid userId, string templateKey) =>
        [.. Items(await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get, $"{Deliveries}?pageSize=200", null, HttpStatusCode.OK))
            .Where(d => d.GetProperty("userId").GetGuid() == userId && Text(d, "templateKey") == templateKey)];

    private static async Task<JsonElement> RetryAsync(ConversationWorld w, JsonElement delivery) =>
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"{Deliveries}/{Id(delivery)}/retry", null, HttpStatusCode.OK);

    /// <summary>What a module does when it handles its event.</summary>
    private async Task SendAsync(Func<INotificationSender, Task> send)
    {
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await send(scope.ServiceProvider.GetRequiredService<INotificationSender>());
    }
}
