using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Supervisors see which guardian read their messages, and when each was first read. Nobody sees what staff
/// read, because it is not recorded.</summary>
public sealed class ReadMarkTests(ApiFactory factory) : LiveTestBase(factory)
{
    private static JsonElement[] ReadBy(JsonElement message) => [.. message.GetProperty("readBy").EnumerateArray()];

    private static async Task<(Guid UserId, DateTimeOffset At)[]> ReadersAsync(HttpClient reader, Guid id, Guid messageId) =>
        [.. ReadBy(await ReadMessageAsync(reader, id, messageId)).Select(r => (r.GetProperty("userId").GetGuid(), r.GetProperty("readAt").GetDateTimeOffset()))];

    private Task<long> RowsAsync() => Factory.ScalarAsync<long>(
        "select (select count(*) from conversations.read_marks) + (select count(*) from conversations.message_reads)");

    [Fact]
    public async Task EachMessage_SaysWhoReadIt_AndWhenItWasFirstRead()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid hudas = Id(await WriteAsync(await w.HudaAsync(), id, "رد هدى"));
        Guid omars = Id(await WriteAsync(await w.OmarAsync(), id, "رد عمر"));
        Guid laylas = Id(await WriteAsync(await w.LaylaAsync(), id, "رد ليلى"));
        Assert.Empty(await ReadersAsync(await w.HudaAsync(), id, hudas));

        // Khaled reads the first two at once, and the last one later.
        await ReadUpToAsync(await w.KhaledAsync(), id, omars);
        (Guid UserId, DateTimeOffset At) first = Assert.Single(await ReadersAsync(await w.HudaAsync(), id, hudas));
        Assert.Equal(w.KhaledId, first.UserId);
        Assert.InRange(first.At, DateTimeOffset.UtcNow.AddSeconds(-30), DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal([first], await ReadersAsync(await w.HudaAsync(), id, omars));
        Assert.Empty(await ReadersAsync(await w.HudaAsync(), id, laylas));

        Factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await ReadUpToAsync(await w.KhaledAsync(), id, laylas);
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await ReadUpToAsync(await w.HindAsync(), id, laylas);

        // Every Supervisor sees the same of every message their side wrote.
        foreach (HttpClient reader in new[] { await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync() })
        {
            foreach (Guid early in new[] { hudas, omars })
            {
                (Guid UserId, DateTimeOffset At)[] read = await ReadersAsync(reader, id, early);
                Assert.Equal([w.KhaledId, w.HindId], read.Select(r => r.UserId));
                Assert.Equal(first.At, read[0].At);
            }

            (Guid UserId, DateTimeOffset At)[] last = await ReadersAsync(reader, id, laylas);
            Assert.Equal([w.KhaledId, w.HindId], last.Select(r => r.UserId));
            Assert.InRange(last[0].At - first.At, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5.9));
        }

        JsonElement entry = ReadBy(await ReadMessageAsync(await w.HudaAsync(), id, hudas))[0];
        Assert.Equal(["userId", "name", "nameEn", "readAt"], Properties(entry));
        Assert.Equal("خالد محمد علي التجريبي", Text(entry, "name"));
    }

    [Fact]
    public async Task AMessageDeletedBeforeItWasRead_IsNeverRead_AndOneReadBeforeKeepsItsTime()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid seen = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        await ReadUpToAsync(await w.KhaledAsync(), id, seen);
        (Guid UserId, DateTimeOffset At) first = Assert.Single(await ReadersAsync(await w.HudaAsync(), id, seen));
        Guid unseen = Id(await WriteAsync(await w.HudaAsync(), id, "رد خاطئ"));
        await DeleteAsync(await w.HudaAsync(), id, seen);
        await DeleteAsync(await w.HudaAsync(), id, unseen);
        LiveClient huda = await ConnectAsync(await w.HudaAsync());
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));

        // All there is to see of it is that it was deleted.
        await ReadUpToAsync(await w.KhaledAsync(), id, unseen);
        Assert.Empty(await ReadersAsync(await w.HudaAsync(), id, unseen));

        Guid later = Id(await WriteAsync(await w.HudaAsync(), id, "رد آخر"));
        await ReadUpToAsync(await w.KhaledAsync(), id, later);
        await ReadUpToAsync(await w.HindAsync(), id, later);

        Assert.Equal([first], await ReadersAsync(await w.HudaAsync(), id, seen));
        Assert.Empty(await ReadersAsync(await w.HudaAsync(), id, unseen));
        Assert.Equal([w.KhaledId, w.HindId], (await ReadersAsync(await w.HudaAsync(), id, later)).Select(r => r.UserId));
        await huda.NextAsync("messagePosted");
        Assert.Equal(later, (await huda.NextAsync("messagesRead")).Guid("messageId"));
    }

    [Fact]
    public async Task ReadingBackwards_OrAgain_ChangesNothing()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid first = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        Guid second = Id(await WriteAsync(await w.HudaAsync(), id, "رد آخر"));
        LiveClient huda = await ConnectAsync(await w.HudaAsync());

        await ReadUpToAsync(await w.KhaledAsync(), id, second);
        string before = (await ReadConversationAsync(await w.OmarAsync(), id)).GetRawText();
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await ReadUpToAsync(await w.KhaledAsync(), id, first);
        await ReadUpToAsync(await w.KhaledAsync(), id, second);

        Assert.Equal(before, (await ReadConversationAsync(await w.OmarAsync(), id)).GetRawText());
        Assert.Equal(1, await Factory.ScalarAsync<long>("select count(*) from conversations.read_marks"));
        Assert.Equal(second, (await huda.NextAsync("messagesRead")).Guid("messageId"));
        await WriteAsync(await w.KhaledAsync(), id, "شكرا");
        await huda.NextAsync("messagePosted");
    }

    [Fact]
    public async Task ReadingReachesTheSupervisorsLive_AndNoGuardian()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid message = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        LiveClient[] supervisors = [await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.OmarAsync()), await ConnectAsync(await w.LaylaAsync())];
        LiveClient[] guardians = [await ConnectAsync(await w.KhaledAsync()), await ConnectAsync(await w.HindAsync())];

        await ReadUpToAsync(await w.KhaledAsync(), id, message);

        DateTimeOffset readAt = (await ReadersAsync(await w.HudaAsync(), id, message)).Single().At;
        foreach (LiveClient live in supervisors)
        {
            LiveItem read = await live.SkipToAsync("messagesRead");
            Assert.Equal(["conversationId", "messageId", "userId", "name", "nameEn", "readAt"], Properties(read.Data));
            Assert.Equal((id, message, w.KhaledId), (read.Guid("conversationId"), read.Guid("messageId"), read.Guid("userId")));
            Assert.Equal(readAt, read.Data.GetProperty("readAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        }

        await WriteAsync(await w.HindAsync(), id, "سؤال");
        foreach (LiveClient live in guardians)
        {
            await live.NextAsync("messagePosted");
        }
    }

    [Fact]
    public async Task OpeningTheConversation_OrTheNotification_IsNotReading()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid message = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        await Factory.ProcessOutboxAsync();

        await ReadConversationAsync(khaled, id);
        JsonElement told = Items((await SchoolWorld.SendAsync(khaled, HttpMethod.Get, "/api/v1/notifications/me?pageSize=100", null, HttpStatusCode.OK))
            .GetProperty("page")).First(n => Text(n, "link") == $"/conversations/{id}");
        await SchoolWorld.SendAsync(khaled, HttpMethod.Post, $"/api/v1/notifications/me/{Id(told)}/read", null, HttpStatusCode.NoContent);

        Assert.Empty(await ReadersAsync(await w.HudaAsync(), id, message));
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task WhatStaffRead_IsAcceptedAndRecordedNowhere()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        LiveClient khaled = await ConnectAsync(await w.KhaledAsync());
        LiveClient omar = await ConnectAsync(await w.OmarAsync());

        await ReadUpToAsync(await w.HudaAsync(), id, Id(Messages(question)[0]));
        await ReadUpToAsync(await w.LaylaAsync(), id, Id(Messages(question)[0]));

        Assert.Equal(0, await RowsAsync());
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await khaled.NextAsync("messagePosted");
        await omar.NextAsync("messagePosted");
    }

    [Fact]
    public async Task WhatStaffRead_TellsTheOthersNothing()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        await Factory.ProcessOutboxAsync();
        HttpClient[] others = [await w.KhaledAsync(), await w.HindAsync(), await w.OmarAsync(), await w.LaylaAsync()];
        List<LiveClient> connected = [];
        List<string> before = [];
        foreach (HttpClient other in others)
        {
            before.Add(await NotificationsOfAsync(other));
            connected.Add(await ConnectAsync(other));
        }

        await ReadUpToAsync(await w.HudaAsync(), id, Id(Messages(question)[0]));
        await Factory.ProcessOutboxAsync();

        Assert.Equal([true], await ReadAsync(await w.HudaAsync(), id));
        foreach ((HttpClient other, string held) in others.Zip(before))
        {
            Assert.Equal(held, await NotificationsOfAsync(other));
        }

        // The next thing any connection hears of is the message written after it.
        await WriteAsync(await w.HudaAsync(), id, "رد");
        foreach (LiveClient live in connected)
        {
            await live.NextAsync("messagePosted");
        }

        static async Task<string> NotificationsOfAsync(HttpClient client) =>
            (await SchoolWorld.SendAsync(client, HttpMethod.Get, "/api/v1/notifications/me?pageSize=100", null, HttpStatusCode.OK)).GetRawText();
    }

    [Fact]
    public async Task AGuardiansView_HoldsNoPresenceAndNoReadMarks_OfAnyone()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement opened = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(opened);
        Guid message = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        await ConnectAsync(await w.HudaAsync());
        await ConnectAsync(await w.LaylaAsync());
        await ConnectAsync(await w.HindAsync());
        await ConnectAsync(await w.KhaledAsync());
        await ReadUpToAsync(await w.HindAsync(), id, message);
        await ReadUpToAsync(await w.KhaledAsync(), id, message);
        await ReadUpToAsync(await w.HudaAsync(), id, message);
        JsonElement written = await WriteAsync(await w.KhaledAsync(), id, "شكرا");
        JsonElement edited = await EditAsync(await w.KhaledAsync(), id, Id(written), "شكرا لكم");

        JsonElement view = await ReadConversationAsync(await w.KhaledAsync(), id);
        foreach (JsonElement conversation in new[] { view, opened })
        {
            Assert.Equal(["id", "kind", "student", "branchId", "title", "status", "openedBy", "openedAt", "canWrite", "canHideMessages", "canReadAudit", "messages",
                "canManageMembers", "members", "lines", "canActOnHistory", "isHidden"],
                Properties(conversation));
        }

        Assert.All((JsonElement[])[.. Messages(view), .. Messages(opened), written, edited], m =>
            Assert.Equal(["id", "author", "authorRole", "text", "sentAt", "state", "editedAt", "attachments"], Properties(m)));
        foreach (string word in new[] { "presence", "online", "seen", "read\"", "readBy", "readAt" })
        {
            Assert.DoesNotContain(word, view.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ASupervisorsView_HasReadersOnTheMessagesOfTheirSideOnly()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        JsonElement written = await WriteAsync(await w.HudaAsync(), id, "رد");
        Assert.Empty(ReadBy(written));
        await ReadUpToAsync(await w.HindAsync(), id, Id(written));

        JsonElement[] messages = Messages(await ReadConversationAsync(await w.HudaAsync(), id));

        // Hind has read Khaled's message too, which is not the Supervisors' to know.
        Assert.False(messages[0].TryGetProperty("readBy", out _));
        Assert.Equal(w.HindId, Assert.Single(ReadBy(messages[1])).GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task ASupervisorWhoTakesPartAsAGuardian_ReadsAsOne()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid message = Id(await WriteAsync(await w.OmarAsync(), id, "رد"));

        await ReadUpToAsync(await w.HudaAsync(), id, message);

        Assert.Equal(w.HudaId, Assert.Single(await ReadersAsync(await w.OmarAsync(), id, message)).UserId);
        JsonElement hudas = await ReadConversationAsync(await w.HudaAsync(), id);
        Assert.False(hudas.TryGetProperty("presence", out _));
        Assert.All(Messages(hudas), m => Assert.False(m.TryGetProperty("readBy", out _)));
    }

    [Fact]
    public async Task ReadingWhatIsNotThere_IsRefused()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        Guid message = Id(Messages(question)[0]);
        Guid elsewhere = Id(Messages(await OpenQuestionAsync(await w.KhaledAsync(), w.Student))[0]);

        foreach (HttpClient outsider in new[]
        {
            await w.ReemAsync(), await w.MaryamAsync(), await w.ManalAsync(), await w.CareTeamMemberAsync(), await w.YaraAsync(),
        })
        {
            await ReadUpToAsync(outsider, id, message, HttpStatusCode.NotFound);
        }

        await ReadUpToAsync(await w.KhaledAsync(), id, elsewhere, HttpStatusCode.NotFound);
        await ReadUpToAsync(await w.KhaledAsync(), id, null, HttpStatusCode.BadRequest);
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task ReadingTwiceAtTheSameTime_IsReadingOnce()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid first = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        Guid second = Id(await WriteAsync(await w.HudaAsync(), id, "رد آخر"));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => ReadUpToAsync(khaled, id, i % 2 == 0 ? first : second)));

        Assert.Single(await ReadersAsync(await w.HudaAsync(), id, first));
        Assert.Single(await ReadersAsync(await w.HudaAsync(), id, second));
    }
}
