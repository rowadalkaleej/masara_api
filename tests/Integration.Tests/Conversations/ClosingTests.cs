using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Closing: by a Supervisor at any time, and by itself when no guardian answers. A closed conversation is still
/// read, and a guardian's message opens it again.</summary>
public sealed class ClosingTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task ASupervisorOfTheBranch_AndTheHeadSupervisor_CloseFromEitherOpenStatus()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.LaylaAsync() })
        {
            Guid waitsForSupervisor = Id(await OpenQuestionAsync(khaled, w.Student));
            Guid waitsForGuardian = Id(await OpenQuestionAsync(khaled, w.Student));
            await WriteAsync(supervisor, waitsForGuardian, "رد");

            foreach (Guid id in new[] { waitsForSupervisor, waitsForGuardian })
            {
                Assert.True((await ReadConversationAsync(supervisor, id)).GetProperty("canClose").GetBoolean());
                await CloseAsync(supervisor, id);
                await StatusIsAsync(w, id, "Closed");
                Assert.False((await ReadConversationAsync(supervisor, id)).GetProperty("canClose").GetBoolean());
            }

            // Two Supervisors may press it at the same time: the second changes nothing.
            await CloseAsync(await w.OmarAsync(), waitsForGuardian);
            await StatusIsAsync(w, waitsForGuardian, "Closed");
        }
    }

    [Fact]
    public async Task EveryoneElse_IsRefused()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        // They take part in it, or read it.
        foreach (HttpClient reader in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.AhmedAsync(), await w.SaraAsync(), await w.NoraAsync() })
        {
            Assert.Equal("conversations.conversations.closing_not_allowed", Text(await CloseAsync(reader, id, HttpStatusCode.Forbidden), "code"));
            Assert.False((await ReadConversationAsync(reader, id)).TryGetProperty("canClose", out _));
        }

        // For these it does not exist. Reem is a Supervisor of another branch.
        foreach (HttpClient outsider in new[]
        {
            await w.CareTeamMemberAsync(), await w.ManalAsync(), await w.ReemAsync(), await w.YaraAsync(), await w.MaryamAsync(),
            await w.PlatformAdministratorAsync(),
        })
        {
            await CloseAsync(outsider, id, HttpStatusCode.NotFound);
        }

        await StatusIsAsync(w, id, "WaitingForSupervisor");
    }

    [Fact]
    public async Task AClosedConversation_IsStillReadByTheGuardians_AndStaysInTheInbox()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid closed = Id(await OpenQuestionAsync(khaled, w.Student, message: "السؤال"));
        await WriteAsync(await w.HudaAsync(), closed, "الرد");
        Guid waiting = Id(await OpenQuestionAsync(khaled, w.Student));

        await CloseAsync(await w.HudaAsync(), closed);

        foreach (HttpClient guardian in new[] { khaled, await w.HindAsync() })
        {
            Assert.Equal(["السؤال", "الرد"], Messages(await ReadConversationAsync(guardian, closed)).Select(m => Text(m, "text")));
            Assert.Equal([(waiting, "WaitingForSupervisor"), (closed, "Closed")], (await MyConversationsAsync(guardian)).Select(c => (Id(c), Text(c, "status")!)));
        }

        Assert.Equal([(waiting, "WaitingForSupervisor"), (closed, "Closed")],
            (await BranchInboxAsync(await w.OmarAsync(), Riyadh)).Select(c => (Id(c), Text(c, "status")!)));
    }

    [Fact]
    public async Task AGuardiansMessage_OpensItAgain()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await CloseAsync(await w.HudaAsync(), id);

        await WriteAsync(await w.HindAsync(), id, "سؤال آخر");

        await StatusIsAsync(w, id, "WaitingForSupervisor");
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await StatusIsAsync(w, id, "WaitingForGuardian");
    }

    [Fact]
    public async Task ASupervisorsMessage_IsDelivered_AndTheConversationStaysClosed()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await CloseAsync(await w.HudaAsync(), id);

        await WriteAsync(await w.OmarAsync(), id, "إضافة");
        await Factory.ProcessOutboxAsync();

        await StatusIsAsync(w, id, "Closed");
        Assert.Equal("إضافة", Text(Messages(await ReadConversationAsync(await w.KhaledAsync(), id))[^1], "text"));
        Assert.Single(await ToldAsync(await w.KhaledAsync()));
    }

    [Fact]
    public async Task WhileTheBranchIsDeactivated_AGuardianDoesNotOpenItAgain()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        await CloseAsync(await w.HudaAsync(), id);
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        Assert.Equal("conversations.questions.branch_inactive", Text(await WriteAsync(khaled, id, "سؤال آخر", HttpStatusCode.Conflict), "code"));

        Assert.Equal("Closed", Text(await ReadConversationAsync(khaled, id), "status"));
    }

    [Fact]
    public async Task ClosingAndOpeningAgain_AreToldLive()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient hind = await ConnectAsync(await w.HindAsync());
        LiveClient omar = await ConnectAsync(await w.OmarAsync());

        await CloseAsync(await w.HudaAsync(), id);
        await CloseAsync(await w.HudaAsync(), id);
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");

        foreach (LiveClient live in new[] { hind, omar })
        {
            LiveItem closed = await live.SkipToAsync("statusChanged");
            Assert.Equal((id, "Closed"), (closed.Guid("conversationId"), Text(closed.Data, "status")));

            // The second time nothing was closed, so the message is next.
            await live.NextAsync("messagePosted");
            Assert.Equal("WaitingForSupervisor", Text((await live.NextAsync("statusChanged")).Data, "status"));
        }
    }

    [Fact]
    public async Task WithoutAGuardiansAnswer_ItClosesByItself_14DaysAfterTheLastMessageOfASupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        w.MoveOn(TimeSpan.FromDays(5));
        await WriteAsync(await w.OmarAsync(), id, "إضافة");

        // No setting has a say in it.
        await SetResponseTimeAsync(await w.HudaAsync(), 30);

        w.MoveOn(TimeSpan.FromDays(13));
        await RunInboxJobAsync();
        await StatusIsAsync(w, id, "WaitingForGuardian");

        w.MoveOn(TimeSpan.FromDays(1));
        LiveClient hind = await ConnectAsync(await w.HindAsync());
        await RunInboxJobAsync();
        await RunInboxJobAsync();
        await StatusIsAsync(w, id, "Closed");
        Assert.Equal((id, "Closed"), await NextStatusAsync(hind));

        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        Assert.Equal((id, "WaitingForSupervisor"), await NextStatusAsync(hind));

        static async Task<(Guid, string?)> NextStatusAsync(LiveClient live)
        {
            LiveItem changed = await live.SkipToAsync("statusChanged");
            return (changed.Guid("conversationId"), Text(changed.Data, "status"));
        }
    }

    [Fact]
    public async Task WhatWaitsForASupervisor_NeverClosesByItself()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await WriteAsync(await w.HindAsync(), id, "سؤال آخر");

        w.MoveOn(TimeSpan.FromDays(100));
        await RunInboxJobAsync();

        await StatusIsAsync(w, id, "WaitingForSupervisor");
    }

    [Fact]
    public async Task InADeactivatedBranch_WhatWaitsForAGuardian_StillClosesByItself()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        w.MoveOn(TimeSpan.FromDays(13));
        await RunInboxJobAsync();
        Assert.Equal("WaitingForGuardian", Text(await ReadConversationAsync(await w.KhaledAsync(), id), "status"));

        w.MoveOn(TimeSpan.FromDays(1));
        await RunInboxJobAsync();
        Assert.Equal("Closed", Text(await ReadConversationAsync(await w.KhaledAsync(), id), "status"));
    }

    /// <summary>As a guardian and a Supervisor read it, in the conversation and in their lists.</summary>
    private async Task StatusIsAsync(ConversationWorld w, Guid id, string expected)
    {
        HttpClient khaled = await w.KhaledAsync();
        HttpClient huda = await w.HudaAsync();
        foreach (JsonElement shown in new[]
        {
            await ReadConversationAsync(khaled, id), await ReadConversationAsync(huda, id),
            (await MyConversationsAsync(khaled)).Single(c => Id(c) == id), (await BranchInboxAsync(huda, Riyadh)).Single(c => Id(c) == id),
        })
        {
            Assert.Equal(expected, Text(shown, "status"));
        }
    }
}
