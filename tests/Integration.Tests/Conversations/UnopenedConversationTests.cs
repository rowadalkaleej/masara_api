using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>What a guardian has not opened yet, for the cards of their home page and the count in their menu: the conversations
/// with a message of the school that they have not read.</summary>
public sealed class UnopenedConversationTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private static async Task<JsonElement[]> UnopenedAsync(HttpClient client) =>
        [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/mine/unopened", null, HttpStatusCode.OK)).EnumerateArray()];

    private static async Task<Guid[]> UnopenedIdsAsync(HttpClient client) =>
        [.. (await UnopenedAsync(client)).Select(c => c.GetProperty("conversationId").GetGuid())];

    [Fact]
    public async Task ANewMessage_IsNewForEachGuardian_UntilThatOneOpensTheConversation()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient hind = await w.HindAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        Assert.Empty(await UnopenedAsync(khaled));

        Guid answer = Id(await WriteAsync(await w.HudaAsync(), id, "رد هدى"));

        // Where it is and which child it is about, and never what it says.
        JsonElement item = Assert.Single(await UnopenedAsync(khaled));
        Assert.Equal(["conversationId", "studentId", "hasNewMessage"], item.EnumerateObject().Select(p => p.Name));
        Assert.True(item.GetProperty("hasNewMessage").GetBoolean());
        Assert.Equal((id, w.Student), (item.GetProperty("conversationId").GetGuid(), item.GetProperty("studentId").GetGuid()));

        await LiveTestBase.ReadUpToAsync(khaled, id, answer);
        Assert.Empty(await UnopenedAsync(khaled));
        Assert.Equal([id], await UnopenedIdsAsync(hind));

        await WriteAsync(await w.LaylaAsync(), id, "إضافة ليلى");
        Assert.Equal([id], await UnopenedIdsAsync(khaled));
    }

    [Fact]
    public async Task EachConversationCountsOnce_WithTheChildItIsAbout_TheOneWrittenInLastFirst()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid first = Id(await OpenQuestionAsync(khaled, w.Student, "الواجبات"));
        Guid second = Id(await OpenQuestionAsync(khaled, w.Student, "الحضور"));
        Guid nephews = Id(await OpenQuestionAsync(khaled, nephew));
        await WriteAsync(await w.HudaAsync(), first, "رد");
        await WriteAsync(await w.HudaAsync(), first, "رد آخر");
        await WriteAsync(await w.ReemAsync(), nephews, "رد ريم");
        Guid last = Id(await WriteAsync(await w.OmarAsync(), second, "رد عمر"));

        Assert.Equal([(second, w.Student), (nephews, nephew), (first, w.Student)],
            (await UnopenedAsync(khaled)).Select(c => (c.GetProperty("conversationId").GetGuid(), c.GetProperty("studentId").GetGuid())));

        await LiveTestBase.ReadUpToAsync(khaled, second, last);
        Assert.Equal([nephews, first], await UnopenedIdsAsync(khaled));
    }

    [Fact]
    public async Task WhatTheGuardiansWrite_AndWhatCannotBeReadAnyMore_IsNotNew()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient huda = await w.HudaAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        await WriteAsync(await w.HindAsync(), id, "إضافة هند");
        Assert.Empty(await UnopenedAsync(khaled));

        Guid mistake = Id(await WriteAsync(huda, id, "رد خاطئ"));
        Assert.Equal([id], await UnopenedIdsAsync(khaled));
        await DeleteAsync(huda, id, mistake);
        Assert.Empty(await UnopenedAsync(khaled));

        // Closing is no message. A hidden conversation is gone for the guardians.
        await WriteAsync(huda, id, "رد");
        await CloseAsync(huda, id);
        Assert.Equal([id], await UnopenedIdsAsync(khaled));
        await HideConversationAsync(await w.LaylaAsync(), id);
        Assert.Empty(await UnopenedAsync(khaled));
    }

    [Fact]
    public async Task TheMessageOfAnAddedCareTeamMember_IsNewToo()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);

        await WriteAsync(await w.CareTeamMemberAsync(), id, "ملاحظة من المعلم");

        Assert.Equal([id], await UnopenedIdsAsync(await w.KhaledAsync()));
    }

    [Fact]
    public async Task OnlyTheChildrenAGuardianHasAccessTo_AndNoneWhoLeftTheSchool()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        await w.AddKhaledsNephewInJeddahAsync();
        await WriteAsync(await w.HudaAsync(), id, "رد");

        Assert.Empty(await UnopenedAsync(await w.MaryamAsync()));

        // What Khaled reads then is not recorded, so nothing would take it off the count.
        await SetStatusAsync(w, w.Student, "Withdrawn");
        Assert.Empty(await UnopenedAsync(khaled));
    }

    [Fact]
    public async Task TheStaffHaveNoSuchCount()
    {
        using ConversationWorld w = await WorldAsync();
        foreach (HttpClient staff in new[] { await w.HudaAsync(), await w.LaylaAsync(), await w.SaraAsync(), await w.NoraAsync() })
        {
            await SchoolWorld.SendAsync(staff, HttpMethod.Get, $"{Conversations}/mine/unopened", null, HttpStatusCode.Forbidden);
        }
    }
}
