using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>How many conversations wait for a Supervisor in one branch, for the count on the Branch inbox in the menu of a
/// Supervisor. Nobody else has that count.</summary>
public sealed class WaitingConversationTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private static async Task<int> WaitingAsync(HttpClient client, Guid branchId)
    {
        JsonElement waiting = await SchoolWorld.SendAsync(client, HttpMethod.Get, Url(branchId), null, HttpStatusCode.OK);
        return Assert.Single(waiting.EnumerateObject(), p => p.Name == "count").Value.GetInt32();
    }

    private static string Url(Guid branchId) => $"{Conversations}/branches/{branchId}/inbox/waiting";

    [Fact]
    public async Task AllThatWait_AreCounted_UntilOneIsAnsweredOrClosed()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient huda = await w.HudaAsync();
        HttpClient omar = await w.OmarAsync();
        Assert.Equal(0, await WaitingAsync(huda, Riyadh));

        // They have waited for a moment only: none is overdue.
        Guid first = Id(await OpenQuestionAsync(khaled, w.Student, "الواجبات"));
        Guid second = Id(await OpenQuestionAsync(khaled, w.Student, "الحضور"));
        Assert.All(await BranchInboxAsync(huda, Riyadh), c => Assert.False(Flag(c, "isOverdue")));
        Assert.Equal(2, await WaitingAsync(huda, Riyadh));

        await WriteAsync(omar, first, "رد عمر");
        Assert.Equal(1, await WaitingAsync(huda, Riyadh));
        await CloseAsync(huda, second);
        Assert.Equal(0, await WaitingAsync(huda, Riyadh));

        // A guardian who writes again has it wait again, also in a closed one.
        await WriteAsync(khaled, first, "سؤال آخر");
        await WriteAsync(khaled, second, "سؤال آخر");
        Assert.Equal(2, await WaitingAsync(omar, Riyadh));
    }

    [Fact]
    public async Task ASupervisorOfSeveralBranches_HasACountForEach()
    {
        using ConversationWorld w = await WorldAsync();
        await w.AddStaffAsync("nasser", ConversationWorld.Supervisor, Riyadh, Jeddah);
        HttpClient nasser = await w.StaffAsync("nasser");
        HttpClient khaled = await w.KhaledAsync();
        await OpenQuestionAsync(khaled, w.Student);
        await OpenQuestionAsync(khaled, w.Student);
        await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync());

        Assert.Equal((2, 1), (await WaitingAsync(nasser, Riyadh), await WaitingAsync(nasser, Jeddah)));
    }

    [Fact]
    public async Task WhatNobodyCanAnswer_BecauseTheStudentIsSuspended_DoesNotWait()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);
        Assert.Equal(0, await WaitingAsync(await w.HudaAsync(), Riyadh));

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        Assert.Equal(1, await WaitingAsync(await w.HudaAsync(), Riyadh));
    }

    [Fact]
    public async Task AHiddenConversation_DoesNotWait()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        await HideConversationAsync(await w.LaylaAsync(), id);

        Assert.Equal(0, await WaitingAsync(await w.HudaAsync(), Riyadh));
    }

    [Fact]
    public async Task WhoeverIsNoSupervisorOfTheBranch_HasNoCount_AlsoWhenTheyReadTheInbox()
    {
        using ConversationWorld w = await WorldAsync();
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);

        foreach (HttpClient reader in new[] { await w.LaylaAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.AhmedAsync() })
        {
            Assert.Single(await BranchInboxAsync(reader, Riyadh));
            await RefusedAsync(reader);
        }

        foreach (HttpClient outsider in new[]
        {
            await w.ReemAsync(), await w.CareTeamMemberAsync(), await w.PlatformAdministratorAsync(), await w.KhaledAsync(),
        })
        {
            await RefusedAsync(outsider);
        }

        Task RefusedAsync(HttpClient client) => AssertRefusedAsync(HttpStatusCode.NotFound, "common.not_found", client.GetAsync(TestApi.Url(Url(Riyadh))));
    }
}
