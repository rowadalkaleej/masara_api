using System.Net;
using System.Text.Json;
using Conversations.Contracts;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests.Conversations;

/// <summary>The Head Supervisor hides a whole conversation: from then on only they reach it, to read it and its audit.</summary>
public sealed class HiddenConversationTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string AlreadyHidden = "conversations.history.already_hidden";
    private const string MemberAdded = "conversations.member_added";

    [Fact]
    public async Task TheHeadSupervisor_HidesAConversation_WithAReason_AndReadsItAndItsAudit()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, message: "نص السؤال"));
        JsonElement message = await WriteWithFilesAsync(await w.KhaledAsync(), id, "ملف", [TestFile.Pdf()]);
        JsonElement before = await ReadConversationAsync(layla, id);
        Assert.Equal((true, false), (Flag(before, "canActOnHistory"), Flag(before, "isHidden")));

        foreach (string? none in new[] { null, "", "   ", new string('س', 501) })
        {
            Assert.Contains("\"reason\"", (await HideConversationAsync(layla, id, none, HttpStatusCode.BadRequest)).GetRawText(), StringComparison.Ordinal);
        }

        Assert.False(Flag(await ReadConversationAsync(layla, id), "isHidden"));
        DateTimeOffset now = Factory.Clock.GetUtcNow();
        await HideConversationAsync(layla, id, $"  {new string('س', 500)}  ");

        JsonElement hidden = await ReadConversationAsync(layla, id);
        Assert.True(Flag(hidden, "isHidden"));
        Assert.All(["canWrite", "canClose", "canManageMembers", "canActOnHistory", "canHideMessages"], flag => Assert.False(Flag(hidden, flag), flag));
        Assert.True(Flag(hidden, "canReadAudit"));
        Assert.Equal(["نص السؤال", "ملف"], Messages(hidden).Select(m => Text(m, "text")));
        Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(layla, id, Id(Attachments(message)[0]))).StatusCode);

        JsonElement entry = Assert.Single((await AuditAsync(layla, id)).EnumerateArray());
        Assert.Equal("ConversationHidden", Text(entry, "action"));
        Assert.Equal(new string('س', 500), Text(entry, "reason"));
        Assert.Equal(await Factory.UserIdAsync("layla@masara.test"), entry.GetProperty("by").GetProperty("userId").GetGuid());
        Assert.InRange(entry.GetProperty("at").GetDateTimeOffset(), now.AddSeconds(-1), now.AddMinutes(1));
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("messageId").ValueKind);
        Assert.Equal("", Text(entry, "oldText"));
    }

    [Fact]
    public async Task NobodyElse_ActsOnTheHistory()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);

        (HttpClient Client, HttpStatusCode Refused, string Code)[] people =
        [
            .. new[]
            {
                await w.HudaAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.CareTeamMemberAsync(), await w.KhaledAsync(), await w.AhmedAsync(),
            }.Select(c => (c, HttpStatusCode.Forbidden, "conversations.history.not_allowed")),
            .. new[] { await w.ReemAsync(), await w.MaryamAsync(), await w.PlatformAdministratorAsync() }
                .Select(c => (c, HttpStatusCode.NotFound, "conversations.conversations.not_found")),
        ];
        foreach ((HttpClient client, HttpStatusCode refused, string code) in people)
        {
            Assert.Equal(code, Text(await HideConversationAsync(client, id, expected: refused), "code"));
            Assert.Equal(code, Text(await MoveAsync(client, id, w.OtherStudent, expected: refused), "code"));
            Assert.Equal(code, Text(await MoveCandidatesAsync(client, id, refused), "code"));
            if (refused == HttpStatusCode.Forbidden)
            {
                Assert.False(Flag(await ReadConversationAsync(client, id), "canActOnHistory"));
            }
        }

        Assert.Empty((await AuditAsync(await w.LaylaAsync(), id)).EnumerateArray());
    }

    [Fact]
    public async Task AHiddenConversation_IsOutOfReachOfEveryoneElse_OnEveryRoute()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        (Guid id, Dictionary<HttpClient, Guid> messages, Guid file) = await FilledAsync(w);
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Guid shown = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), shown, w.CareTeamMemberId);
        // Said a moment before: the next one would be answered from memory.
        await TypeAsync(await w.KhaledAsync(), id);

        await HideConversationAsync(await w.LaylaAsync(), id);

        foreach (HttpClient client in new[]
        {
            await w.KhaledAsync(), await w.HindAsync(), await w.HudaAsync(), await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.NoraAsync(),
            await w.AhmedAsync(),
        })
        {
            Guid message = messages.GetValueOrDefault(client, messages.Values.First());
            foreach ((HttpMethod method, string path, object? body) in Routes(message, file, w))
            {
                JsonElement refused = await SchoolWorld.SendAsync(client, method, $"{Conversations}/{id}{path}", body, HttpStatusCode.NotFound);
                Assert.Equal("conversations.conversations.not_found", Text(refused, "code"));
            }
        }

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            Assert.Equal([shown], (await MyConversationsAsync(guardian)).Select(Id));
        }

        foreach (HttpClient reader in new[] { await w.HudaAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.AhmedAsync() })
        {
            JsonElement inbox = await SchoolWorld.SendAsync(reader, HttpMethod.Get, $"{Conversations}/branches/{Riyadh}/inbox", null, HttpStatusCode.OK);
            JsonElement item = Assert.Single(Items(inbox));
            Assert.Equal(shown, Id(item));
            Assert.False(item.TryGetProperty("isHidden", out _));
            Assert.Equal(1, inbox.GetProperty("totalCount").GetInt32());
        }

        Assert.Equal([shown], (await AddedToAsync(await w.CareTeamMemberAsync())).Select(Id));
        // The Head Supervisor finds it again in the inbox, and nothing is erased.
        Assert.Equal([(shown, false), (id, true)], (await BranchInboxAsync(await w.LaylaAsync(), Riyadh)).Select(i => (Id(i), Flag(i, "isHidden"))));
        Assert.Equal(messages.Count + 1, Messages(await ReadConversationAsync(await w.LaylaAsync(), id)).Length);
    }

    [Fact]
    public async Task AHiddenConversation_IsFrozen_ForTheHeadSupervisorToo()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        HttpClient layla = await w.LaylaAsync();
        (Guid id, Dictionary<HttpClient, Guid> messages, Guid file) = await FilledAsync(w);
        Guid own = Id(await WriteAsync(layla, id, "رد ليلى"));
        await HideConversationAsync(layla, id);
        string before = (await ReadConversationAsync(layla, id)).GetRawText();

        string[] reads = ["", "/audit", $"/attachments/{file}", "/read"];
        foreach (Guid message in new[] { own, messages[await w.KhaledAsync()] })
        {
            foreach ((HttpMethod method, string path, object? body) in Routes(message, file, w).Where(r => !reads.Contains(r.Path)))
            {
                Assert.Equal(AlreadyHidden, Text(await SchoolWorld.SendAsync(layla, method, $"{Conversations}/{id}{path}", body, HttpStatusCode.Conflict), "code"));
            }
        }

        await ReadUpToAsync(layla, id, own);
        Assert.Equal(before, (await ReadConversationAsync(layla, id)).GetRawText());
        Assert.Single((await AuditAsync(layla, id)).EnumerateArray());
    }

    [Fact]
    public async Task AHeadSupervisorWhoIsAGuardianToo_ActsOnTheHistory_AndStillReadsWhatTheyHid()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid laylaId = await Factory.UserIdAsync("layla@masara.test");
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = laylaId, link = new { relation = "Aunt", hasAccess = true } });
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Assert.Equal("Guardian", Text(await WriteAsync(layla, id, "إضافة"), "authorRole"));
        await EditAsync(layla, id, Id(await WriteAsync(layla, id, "نص قديم")), "نص جديد");
        JsonElement read = await ReadConversationAsync(layla, id);
        Assert.Equal((true, true), (Flag(read, "canActOnHistory"), Flag(read, "canReadAudit")));
        Assert.Equal("Edited", Text(Assert.Single((await AuditAsync(layla, id)).EnumerateArray()), "action"));

        await HideConversationAsync(layla, id);

        Assert.True(Flag(await ReadConversationAsync(layla, id), "isHidden"));
        Assert.Equal(["Edited", "ConversationHidden"], (await AuditAsync(layla, id)).EnumerateArray().Select(e => Text(e, "action")));
        Assert.Equal(AlreadyHidden, Text(await WriteAsync(layla, id, "إضافة", HttpStatusCode.Conflict), "code"));
        Assert.Empty(await MyConversationsAsync(layla));
        Assert.True(Flag(Assert.Single(await BranchInboxAsync(layla, Riyadh)), "isHidden"));
    }

    [Fact]
    public async Task WhatWasOnItsWay_WhenItWasHidden_IsToldToNobody()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        HttpClient layla = await w.LaylaAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(layla, id, "رد ليلى");
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");

        await HideConversationAsync(layla, id);
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient client in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.HudaAsync(), await w.OmarAsync(), layla, await w.CareTeamMemberAsync() })
        {
            Assert.Empty(await ToldAsync(client));
            Assert.Empty(await ToldAsync(client, MemberAdded));
        }

        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains(id.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task AHiddenConversation_IsNeitherOverdue_NorReminded_NorClosedByItself()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid shown = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid hidden = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid onItsWay = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid answered = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), answered, "رد");
        await HideConversationAsync(await w.LaylaAsync(), hidden);
        await HideConversationAsync(await w.LaylaAsync(), answered);
        await Factory.ProcessOutboxAsync();

        w.MoveTo(DayOfWeek.Tuesday, 11);
        Assert.Equal(new[] { shown, onItsWay }.Order(), (await OverdueAsync()).Order());
        await RunInboxJobAsync();
        // The reminder is on the outbox by now.
        await HideConversationAsync(await w.LaylaAsync(), onItsWay);
        await Factory.ProcessOutboxAsync();

        Assert.Equal([shown], await OverdueAsync());
        Assert.Equal([$"/conversations/{shown}"], (await ToldAsync(await w.HudaAsync(), "conversations.overdue")).Select(n => Text(n, "link")));
        Assert.Equal([shown], (await BranchInboxAsync(await w.LaylaAsync(), Riyadh)).Where(i => Flag(i, "isOverdue")).Select(Id));

        w.MoveOn(TimeSpan.FromDays(15));
        await RunInboxJobAsync();
        Assert.Equal("WaitingForGuardian", Text(await ReadConversationAsync(await w.LaylaAsync(), answered), "status"));

        async Task<IEnumerable<Guid>> OverdueAsync()
        {
            await using AsyncServiceScope scope = Factory.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<IOverdueConversations>().GetAsync(Riyadh)).Select(c => c.Id);
        }
    }

    [Fact]
    public async Task Hiding_IsToldLive_AndNothingFollows()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid shown = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        LiveClient outsider = await ConnectAsync(await w.ReemAsync());
        // The Head Supervisor too: another window of theirs reads again.
        LiveClient[] readers =
        [
            await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.LaylaAsync()), await ConnectAsync(await w.CareTeamMemberAsync()),
            await ConnectAsync(await w.SaraAsync()), await ConnectAsync(await w.AhmedAsync()), await ConnectAsync(await w.HindAsync()),
        ];

        await HideConversationAsync(await w.LaylaAsync(), id);

        foreach (LiveClient reader in readers)
        {
            LiveItem gone = await reader.SkipToAsync("conversationGone");
            Assert.Equal(["conversationId"], Properties(gone.Data));
            Assert.Equal(id, gone.Guid("conversationId"));
        }

        // The presence of the guardians is still told, by the conversation that is left, although the hidden one is newer.
        LiveClient khaleds = await ConnectAsync(await w.KhaledAsync());
        Assert.Equal(w.KhaledId, (await readers[0].NextAsync("presence")).Guid("userId"));
        await WriteAsync(await w.HudaAsync(), shown, "رد");
        Assert.Equal(shown, (await khaleds.NextAsync("messagePosted")).Guid("conversationId"));
        Guid jeddahs = Id(await OpenQuestionAsync(await w.KhaledAsync(), await w.AddKhaledsNephewInJeddahAsync()));
        Assert.Equal(jeddahs, (await outsider.NextAsync("conversationOpened")).Guid("conversationId"));
    }

    [Fact]
    public async Task WhatWasBeingChanged_WhileItWasHidden_IsRefused()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        StudentsTrouble trouble = new();
        using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        HttpClient khaled = On(host, await w.KhaledAsync());

        // The first question after who they are is answered, and the conversation is hidden before anything is changed.
        foreach (Func<Guid, Guid, Task> change in new Func<Guid, Guid, Task>[]
        {
            (id, _) => WriteAsync(khaled, id, "سؤال", HttpStatusCode.NotFound),
            (id, message) => EditAsync(khaled, id, message, "نص جديد", HttpStatusCode.NotFound),
            (id, message) => DeleteAsync(khaled, id, message, HttpStatusCode.NotFound),
            (id, message) => ReadUpToAsync(khaled, id, message, HttpStatusCode.NotFound),
        })
        {
            Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
            Guid message = Id(await WriteAsync(await w.KhaledAsync(), id, "نص"));
            int asked = 0;
            trouble.WhenAskedAbout = _ => Interlocked.Increment(ref asked) == 1 ? HideConversationAsync(layla, id) : Task.CompletedTask;

            await change(id, message);

            Assert.Equal(1, asked);
            JsonElement read = await ReadConversationAsync(layla, id);
            Assert.Equal(["كيف نساعده في المنزل؟", "نص"], Messages(read).Select(m => Text(m, "text")));
            Assert.Single((await AuditAsync(layla, id)).EnumerateArray());
        }
    }

    /// <summary>A conversation with a file, a member who writes, and a message of each.</summary>
    private static async Task<(Guid Id, Dictionary<HttpClient, Guid> Messages, Guid File)> FilledAsync(ConversationWorld w)
    {
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        JsonElement message = await WriteWithFilesAsync(await w.KhaledAsync(), id, "نص", [TestFile.Pdf()]);
        return (id, new Dictionary<HttpClient, Guid>
        {
            [await w.KhaledAsync()] = Id(message),
            [await w.HudaAsync()] = Id(await WriteAsync(await w.HudaAsync(), id, "رد")),
            [await w.CareTeamMemberAsync()] = Id(await WriteAsync(await w.CareTeamMemberAsync(), id, "رد")),
        }, Id(Attachments(message)[0]));
    }

    /// <summary>Every route of one conversation, with a request that would be right.</summary>
    private static (HttpMethod Method, string Path, object? Body)[] Routes(Guid message, Guid file, ConversationWorld w) =>
    [
        (HttpMethod.Get, "", null),
        (HttpMethod.Get, "/audit", null),
        (HttpMethod.Get, $"/attachments/{file}", null),
        (HttpMethod.Post, "/messages", new { text = "نص" }),
        (HttpMethod.Put, $"/messages/{message}", new { text = "نص جديد" }),
        (HttpMethod.Post, $"/messages/{message}/delete", null),
        (HttpMethod.Post, $"/messages/{message}/hide", null),
        (HttpMethod.Post, "/typing", null),
        (HttpMethod.Post, "/read", new { messageId = message }),
        (HttpMethod.Post, "/close", null),
        (HttpMethod.Get, "/members/candidates", null),
        (HttpMethod.Post, "/members", new { userId = w.CareTeamMemberId, permission = "Read" }),
        (HttpMethod.Put, $"/members/{w.CareTeamMemberId}", new { permission = "Read" }),
        (HttpMethod.Post, $"/members/{w.CareTeamMemberId}/remove", null),
        (HttpMethod.Post, "/hide", new { reason = "سبب" }),
        (HttpMethod.Get, "/move/candidates", null),
        (HttpMethod.Post, "/move", new { studentId = w.OtherStudent, reason = "سبب" }),
    ];
}
