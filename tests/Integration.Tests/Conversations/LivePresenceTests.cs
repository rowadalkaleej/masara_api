using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Integration.Tests.Conversations;

/// <summary>Supervisors see which guardians are online and when they were last seen; nobody sees it of anyone else.</summary>
public sealed class LivePresenceTests(ApiFactory factory) : LiveTestBase(factory)
{
    private static JsonElement[] Presence(JsonElement conversation) => [.. conversation.GetProperty("presence").EnumerateArray()];

    private static async Task<JsonElement> PresenceOfAsync(HttpClient reader, Guid id, Guid userId) =>
        Presence(await ReadConversationAsync(reader, id)).Single(p => p.GetProperty("userId").GetGuid() == userId);

    private static bool IsOnline(JsonElement presence) => presence.GetProperty("isOnline").GetBoolean();

    private static DateTimeOffset? LastSeenAt(JsonElement presence) =>
        presence.GetProperty("lastSeenAt") is { ValueKind: not JsonValueKind.Null } at ? at.GetDateTimeOffset() : null;

    /// <summary>The server notices a closed connection a little later, and writes the time down.</summary>
    private async Task<DateTimeOffset> SeenLastAsync(Guid userId)
    {
        for (int i = 0; i < 200; i++)
        {
            if (await Factory.ScalarAsync<long>("select count(*) from conversations.last_seen where \"UserId\" = @id", ("id", userId)) == 1)
            {
                return await Factory.ScalarAsync<DateTime>("select \"At\" from conversations.last_seen where \"UserId\" = @id", ("id", userId));
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The end of the connection was not written down.");
    }

    [Fact]
    public async Task ASupervisor_SeesEachGuardianWithAccess_OnlineOrNot()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await ConnectAsync(await w.KhaledAsync());

        // Maryam has no access and is not in the list, although she is online.
        await ConnectAsync(await w.MaryamAsync());

        foreach (HttpClient reader in new[] { await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement[] seen = Presence(await ReadConversationAsync(reader, id));
            Assert.Equal(new[] { w.KhaledId, w.HindId }.Order(), seen.Select(p => p.GetProperty("userId").GetGuid()).Order());
            Assert.All(seen, p => Assert.Equal(["userId", "name", "nameEn", "isOnline", "lastSeenAt"], Properties(p)));
            JsonElement khaled = await PresenceOfAsync(reader, id, w.KhaledId);
            Assert.True(IsOnline(khaled));
            Assert.Null(LastSeenAt(khaled));
            Assert.Equal("خالد محمد علي التجريبي", Text(khaled, "name"));
            JsonElement hind = await PresenceOfAsync(reader, id, w.HindId);
            Assert.False(IsOnline(hind));
            Assert.Null(LastSeenAt(hind));
        }
    }

    [Fact]
    public async Task AGuardian_StaysOnlineForHalfAMinute_AndWasLastSeenWhenTheConnectionEnded()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient first = await ConnectAsync(await w.KhaledAsync());
        LiveItem online = await huda.NextAsync("presence");
        Assert.Equal(["userId", "name", "nameEn", "isOnline", "lastSeenAt"], Properties(online.Data));
        Assert.Equal(w.KhaledId, online.Guid("userId"));
        Assert.True(IsOnline(online.Data));

        // A second connection changes nothing, nor does the end of one of the two.
        LiveClient second = await ConnectAsync(await w.KhaledAsync());
        await first.DisposeAsync();
        await SweepAsync();
        await second.DisposeAsync();
        DateTimeOffset ended = await SeenLastAsync(w.KhaledId);
        Assert.InRange(ended, DateTimeOffset.UtcNow.AddSeconds(-30), DateTimeOffset.UtcNow.AddSeconds(1));

        Factory.Clock.Advance(TimeSpan.FromSeconds(10));
        await SweepAsync();
        Assert.True(IsOnline(await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId)));

        Factory.Clock.Advance(TimeSpan.FromSeconds(21));
        JsonElement gone = await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId);
        Assert.False(IsOnline(gone));
        Assert.Equal(ended, LastSeenAt(gone));

        await SweepAsync();
        LiveItem offline = await huda.NextAsync("presence");
        Assert.Equal(w.KhaledId, offline.Guid("userId"));
        Assert.False(IsOnline(offline.Data));
        Assert.Equal(ended, LastSeenAt(offline.Data));
    }

    [Fact]
    public async Task AGuardianWhoComesBackWithinHalfAMinute_WasNeverAway()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        await huda.NextAsync("presence");
        await khaled.DisposeAsync();
        await SeenLastAsync(w.KhaledId);

        Factory.Clock.Advance(TimeSpan.FromSeconds(20));
        await ConnectAsync(await w.KhaledAsync());
        Factory.Clock.Advance(TimeSpan.FromSeconds(20));
        await SweepAsync();

        Assert.True(IsOnline(await PresenceOfAsync(await w.HudaAsync(), id, w.KhaledId)));
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await huda.NextAsync("messagePosted");
    }

    [Fact]
    public async Task LastSeen_IsWrittenWhileTheConnectionIsOpen_AndSurvivesARestart()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await ConnectAsync(await w.KhaledAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        DateTimeOffset before = Factory.Clock.GetUtcNow();
        await SweepAsync();

        // A host that starts now knows of no connection: the one before it stopped without a word.
        using WebApplicationFactory<Program> restarted = Factory.WithWebHostBuilder(_ => { });
        JsonElement khaled = await PresenceOfAsync(On(restarted, await w.HudaAsync()), id, w.KhaledId);
        Assert.False(IsOnline(khaled));
        Assert.InRange(LastSeenAt(khaled)!.Value, before.AddMilliseconds(-1), Factory.Clock.GetUtcNow());
    }

    [Fact]
    public async Task ChangesOfPresence_ReachOnlyThoseWhoMaySeeThem()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        LiveClient reem = await ConnectAsync(await w.ReemAsync());
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        LiveClient layla = await ConnectAsync(await w.LaylaAsync());

        LiveClient hind = await ConnectAsync(await w.HindAsync());
        Assert.Equal(w.HindId, (await huda.NextAsync("presence")).Guid("userId"));
        Assert.Equal(w.HindId, (await layla.NextAsync("presence")).Guid("userId"));

        // Neither guardian hears of a Supervisor, nor of the other guardian; Huda does not hear of Layla.
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await khaled.NextAsync("messagePosted");
        await hind.NextAsync("messagePosted");
        await huda.NextAsync("messagePosted");

        // Khaled has no conversation in Jeddah yet: his coming online was nothing to Reem.
        await OpenQuestionAsync(await w.KhaledAsync(), nephew);
        await reem.NextAsync("conversationOpened");
        await khaled.DisposeAsync();
        await SeenLastAsync(w.KhaledId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(31));
        await SweepAsync();
        Assert.Equal(w.KhaledId, (await reem.NextAsync("presence")).Guid("userId"));
    }

    [Fact]
    public async Task AGuardianWhoLosesAccess_IsSeenNoMore()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await TakeKhaledsAccessAsync(w);
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        await ConnectAsync(await w.KhaledAsync());
        await ConnectAsync(await w.HindAsync());

        Assert.Equal(w.HindId, (await huda.NextAsync("presence")).Guid("userId"));
        Assert.Equal([w.HindId], Presence(await ReadConversationAsync(await w.HudaAsync(), id)).Select(p => p.GetProperty("userId").GetGuid()));
    }

    [Fact]
    public async Task ThePresenceOfStaff_IsNotEvenWrittenDown()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        await ConnectAsync(await w.HudaAsync());
        LiveClient layla = await ConnectAsync(await w.LaylaAsync());
        await layla.DisposeAsync();
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await SweepAsync();
        await khaled.DisposeAsync();

        await SeenLastAsync(w.KhaledId);
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from conversations.last_seen"));
    }

    [Fact]
    public async Task Presence_ChangesNothingInTheConversation()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        string before = (await ReadConversationAsync(await w.HindAsync(), id)).GetRawText();
        string inbox = (await BranchInboxAsync(await w.HudaAsync(), Riyadh))[0].GetRawText();

        await ConnectAsync(await w.KhaledAsync());
        await ConnectAsync(await w.HudaAsync());

        Assert.Equal(before, (await ReadConversationAsync(await w.HindAsync(), id)).GetRawText());
        Assert.Equal(inbox, (await BranchInboxAsync(await w.HudaAsync(), Riyadh))[0].GetRawText());
    }
}