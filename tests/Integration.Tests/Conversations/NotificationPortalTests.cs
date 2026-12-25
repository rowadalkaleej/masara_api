using System.Net;
using System.Text.Json;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;

namespace Integration.Tests.Conversations;

/// <summary>Each notification says which portal of its reader the link belongs to, as things are when the list is read.
/// Huda is a Supervisor who is a guardian too.</summary>
public sealed class NotificationPortalTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string Mine = "/api/v1/notifications/me";
    private const string Staff = "staff";
    private const string Guardian = "guardian";

    [Fact]
    public async Task EachKindOfLink_SaysItsPortal()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w, w.Student);
        var id = Guid.NewGuid();
        (string? Link, Guid? Student, string? Portal)[] expected =
        [
            (null, w.Student, null),
            ("/my-children", null, Guardian),
            ($"/my-children/{w.Student}", w.Student, Guardian),
            ($"/my-children/{w.Student}/results", w.Student, Guardian),
            ("/my-children?tab=results", null, Guardian),
            // Where it leads does not depend on whose child it is.
            ($"/my-children/{w.OtherStudent}", w.OtherStudent, Guardian),
            ("/my-children-x", w.Student, Staff),
            ($"/students/my-children/{w.Student}", w.Student, Staff),
            ($"/diagnosis/referrals/{id}", w.Student, Staff),
            ($"/conversations/{id}", w.Student, Guardian),
            ($"/conversations/{id}?message=1", w.Student, Guardian),
            ($"/conversations/{Guid.NewGuid()}", w.OtherStudent, Staff),
            ($"/conversations/{Guid.NewGuid()}", null, Staff),
            ("/conversations", w.Student, Staff),
            ("/conversations/inbox", w.Student, Staff),
            ($"/conversations-x/{id}", w.Student, Staff),
        ];
        foreach ((string? link, Guid? student, _) in expected)
        {
            await TellAsync(w.HudaId, link, student);
        }

        JsonElement[] told = await ToldAsync(await w.HudaAsync(), NotificationTemplateKeys.ReferralSubmitted);

        Assert.Equal(expected.Length, told.Length);
        Assert.All(expected, e => Assert.Equal(e.Portal, Text(told.Single(n => Text(n, "link") == e.Link), "portal")));
    }

    [Fact]
    public async Task ASupervisorWhoIsAGuardianOfOneStudent_GetsThatConversationAsAGuardian_AndTheOtherAsStaff()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w, w.Student);
        Guid ofHers = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid ofAnother = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent));
        await WriteAsync(await w.OmarAsync(), ofHers, "رد عمر");
        await Factory.ProcessOutboxAsync();

        Assert.Equal([Guardian], await PortalsAsync(await w.HudaAsync(), ofHers));
        Assert.Equal([Staff], await PortalsAsync(await w.HudaAsync(), ofAnother));
        Assert.Equal([Staff], await PortalsAsync(await w.OmarAsync(), ofHers));
        Assert.Equal([Guardian], await PortalsAsync(await w.KhaledAsync(), ofHers));
    }

    [Fact]
    public async Task ARemovedAccess_AndAChildWhoLeft_NoLongerCount()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w, w.Student);
        await MakeHudaAGuardianAsync(w, w.OtherStudent);
        Guid first = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid second = Id(await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent));
        await Factory.ProcessOutboxAsync();
        Assert.Equal([Guardian], await PortalsAsync(await w.HudaAsync(), first));
        Assert.Equal([Guardian], await PortalsAsync(await w.HudaAsync(), second));

        HttpClient ahmed = await w.AhmedAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/students/{w.Student}/parents/{w.HudaId}",
            new { link = new { relation = "Mother", hasAccess = false } }, HttpStatusCode.OK);
        Assert.Equal([Staff], await PortalsAsync(await w.HudaAsync(), first));
        Assert.Equal([Guardian], await PortalsAsync(await w.HudaAsync(), second));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/students/{w.OtherStudent}/status", new { status = "Withdrawn" }, HttpStatusCode.OK);
        Assert.Equal([Staff], await PortalsAsync(await w.HudaAsync(), second));
    }

    [Fact]
    public async Task TheChildrenAreAskedForOnce_AndOnlyWhenThePageHasAConversation()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w, w.Student);
        await TellAsync(w.HudaId, $"/conversations/{Guid.NewGuid()}", w.Student);
        await TellAsync(w.HudaId, $"/conversations/{Guid.NewGuid()}", w.OtherStudent);
        await TellAsync(w.HudaId, "/my-children", null);
        int asked = 0;
        StudentsTrouble count = new()
        {
            WhenAskedAbout = _ =>
            {
                Interlocked.Increment(ref asked);
                return Task.CompletedTask;
            },
        };
        await using WebApplicationFactory<Program> host = HostWithStudents(count);
        using HttpClient huda = On(host, await w.HudaAsync());

        // The newest is not a conversation, and is alone on the first page.
        JsonElement page = await SchoolWorld.SendAsync(huda, HttpMethod.Get, $"{Mine}?pageSize=1", null, HttpStatusCode.OK);
        Assert.Equal(Guardian, Text(Assert.Single(Items(page.GetProperty("page"))), "portal"));
        Assert.Equal(0, asked);

        page = await SchoolWorld.SendAsync(huda, HttpMethod.Get, Mine, null, HttpStatusCode.OK);
        Assert.Equal([Guardian, Staff, Guardian], Items(page.GetProperty("page")).Select(n => Text(n, "portal")));
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task ReadingAndTheUnreadCount_AreSharedByBothPortals()
    {
        using ConversationWorld w = await WorldAsync();
        await MakeHudaAGuardianAsync(w, w.Student);
        await TellAsync(w.HudaId, $"/diagnosis/referrals/{Guid.NewGuid()}", w.Student);
        await TellAsync(w.HudaId, $"/conversations/{Guid.NewGuid()}", w.Student);
        await TellAsync(w.HudaId, "/my-children", null);
        HttpClient huda = await w.HudaAsync();
        (int unread, JsonElement[] items) = await ListAsync(huda);
        Assert.Equal(3, unread);
        Assert.Equal([Guardian, Guardian, Staff], items.Select(n => Text(n, "portal")));

        await SchoolWorld.SendAsync(huda, HttpMethod.Post, $"{Mine}/{Id(items[1])}/read", null, HttpStatusCode.NoContent);
        (unread, JsonElement[] after) = await ListAsync(huda);
        Assert.Equal(2, unread);
        Assert.Equal([false, true, false], after.Select(n => n.GetProperty("readAt").ValueKind != JsonValueKind.Null));
        Assert.Equal([Guardian, Guardian, Staff], after.Select(n => Text(n, "portal")));
        (unread, JsonElement[] unreadOnly) = await ListAsync(huda, "?unread=true");
        Assert.Equal(2, unread);
        Assert.Equal([Id(items[0]), Id(items[2])], unreadOnly.Select(Id));

        await SchoolWorld.SendAsync(huda, HttpMethod.Post, $"{Mine}/read-all", null, HttpStatusCode.NoContent);
        (unread, after) = await ListAsync(huda);
        Assert.Equal(0, unread);
        Assert.Equal(3, after.Length);
    }

    private static async Task<(int Unread, JsonElement[] Items)> ListAsync(HttpClient client, string query = "")
    {
        JsonElement mine = await SchoolWorld.SendAsync(client, HttpMethod.Get, Mine + query, null, HttpStatusCode.OK);
        return (mine.GetProperty("unreadCount").GetInt32(), Items(mine.GetProperty("page")));
    }

    /// <summary>The different portals of the person's notifications about the conversation.</summary>
    private static async Task<IEnumerable<string?>> PortalsAsync(HttpClient client, Guid conversation) =>
        (await ToldAsync(client)).Where(n => Text(n, "link") == $"/conversations/{conversation}").Select(n => Text(n, "portal")).Distinct();

    /// <summary>With a relation whose access can be taken away again.</summary>
    private static async Task MakeHudaAGuardianAsync(ConversationWorld w, Guid student) =>
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), student, new { userId = w.HudaId, link = new { relation = "Mother", hasAccess = true } });

    /// <summary>Tells the user something with this link, a little later than the one before.</summary>
    private async Task TellAsync(Guid userId, string? link, Guid? studentId)
    {
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationSender>()
            .SendInAppAsync([userId], NotificationTemplateKeys.ReferralSubmitted, new Dictionary<string, string>(), studentId, link);
    }
}
