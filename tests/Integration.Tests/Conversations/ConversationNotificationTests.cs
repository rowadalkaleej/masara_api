using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Who is told about a message, and where: guardians in-app and on the main channel (the console until a
/// provider), Supervisors in-app only, the author never. The main channel carries a link, not the message.</summary>
public sealed class ConversationNotificationTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private const string MessagePosted = "conversations.message_posted";

    /// <summary>The conversation notifications in the person's own in-app list, newest first.</summary>
    private static async Task<JsonElement[]> ToldAsync(HttpClient client)
    {
        JsonElement mine = await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me?pageSize=100", null, HttpStatusCode.OK);
        return [.. Items(mine.GetProperty("page")).Where(n => Text(n, "templateKey") == MessagePosted)];
    }

    /// <summary>The channels outside the app that the user's conversation notifications were sent to, also when it failed (a
    /// Supervisor without a phone, for example, leaves no line on the console).</summary>
    private static async Task<string[]> OutsideChannelsAsync(ConversationWorld w, Guid userId)
    {
        JsonElement log = await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get, "/api/v1/notifications/deliveries?pageSize=100", null, HttpStatusCode.OK);
        return [.. Items(log).Where(d => Text(d, "templateKey") == MessagePosted && d.GetProperty("userId").GetGuid() == userId)
            .Select(d => Text(d, "channel")!).Order(StringComparer.Ordinal)];
    }

    /// <summary>The main-channel messages about the conversation.</summary>
    private string[] MainChannel(Guid conversation) =>
        [.. Factory.Console.Lines.Where(l => l.Contains(conversation.ToString(), StringComparison.Ordinal)
            && l.Contains("[notifications:console]", StringComparison.Ordinal))];

    [Fact]
    public async Task ASupervisorsMessage_ReachesEachGuardianWithAccess_InAppAndOnTheMainChannel()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "عنوان السؤال", "نص الأب"));
        await Factory.ProcessOutboxAsync();
        Assert.Empty(MainChannel(id));

        await WriteAsync(await w.HudaAsync(), id, "نص المشرفة السري");
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            JsonElement told = Assert.Single(await ToldAsync(guardian));
            Assert.Equal($"/conversations/{id}", Text(told, "link"));
            Assert.Equal(w.Student, told.GetProperty("studentId").GetGuid());
            Assert.Contains("عنوان السؤال", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.Contains("عنوان السؤال", Text(told, "bodyEn"), StringComparison.Ordinal);
        }

        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.KhaledId));
        Assert.Equal(["Sms"], await OutsideChannelsAsync(w, w.HindId));
        string[] sent = MainChannel(id);
        Assert.Equal(2, sent.Length);
        Assert.Single(sent, l => l.Contains($"Sms to +9665******{ConversationWorld.KhaledPhoneEnd} ", StringComparison.Ordinal));
        Assert.Single(sent, l => l.Contains($"Sms to +9665******{ConversationWorld.HindPhoneEnd} ", StringComparison.Ordinal));
        Assert.All(sent, l =>
        {
            Assert.Matches($"https?://[^ ]+/conversations/{id}", l);
            Assert.DoesNotContain("نص المشرفة السري", l, StringComparison.Ordinal);
            Assert.DoesNotContain("عنوان السؤال", l, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AGuardianWithoutAccess_IsToldNowhere()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();

        Assert.Empty(await ToldAsync(await w.MaryamAsync()));
        Assert.NotEmpty(MainChannel(id));
        Assert.DoesNotContain(MainChannel(id), l => l.Contains($"******{ConversationWorld.MaryamPhoneEnd} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGuardiansMessage_ReachesEachSupervisorOfTheBranch_InAppOnly()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));

        await WriteAsync(await w.HindAsync(), id, "سؤال آخر");
        await Factory.ProcessOutboxAsync();

        Assert.Equal(2, (await ToldAsync(await w.HudaAsync())).Length);
        Assert.Equal(2, (await ToldAsync(await w.OmarAsync())).Length);
        Assert.Empty(await OutsideChannelsAsync(w, w.HudaId));
        Assert.Empty(await OutsideChannelsAsync(w, w.OmarId));
        Assert.Empty(MainChannel(id));

        foreach (HttpClient other in new[]
        {
            await w.KhaledAsync(), await w.HindAsync(), await w.ReemAsync(), await w.LaylaAsync(), await w.SaraAsync(), await w.CareTeamMemberAsync(),
        })
        {
            Assert.Empty(await ToldAsync(other));
        }
    }

    [Fact]
    public async Task AMessageDeletedOrHiddenBeforeAnyoneIsTold_IsToldToNobody()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync()));

        await DeleteAsync(await w.HudaAsync(), id, Id(await WriteAsync(await w.HudaAsync(), id, "رد خاطئ")));
        await HideAsync(await w.HudaAsync(), id, Id(await WriteAsync(await w.HindAsync(), id, "كلام مسيء")));
        await Factory.ProcessOutboxAsync();

        Assert.Empty(await ToldAsync(await w.KhaledAsync()));
        Assert.Empty(await ToldAsync(await w.HindAsync()));
        Assert.Empty(MainChannel(id));
        Assert.Single(await ToldAsync(await w.HudaAsync()));
    }

    [Fact]
    public async Task TheAuthor_IsNeverToldAboutTheirOwnMessage()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.KhaledAsync()));

        // Huda was told about the question once; her own reply adds nothing, for her or for Omar.
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Single(await ToldAsync(await w.OmarAsync()));
    }
}
