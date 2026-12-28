using System.Net;
using System.Text.Json;
using Integration.Tests.Iep;

namespace Integration.Tests.Conversations;

/// <summary>masara_docs issue 101: the one conversation about a published progress report, with the people of the tests of the reports.</summary>
public sealed class ReportDiscussionTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Conversations = "/api/v1/conversations";
    private const string Codes = "conversations.report_discussions";
    private const string NotAllowed = $"{Codes}.opening_not_allowed";

    [Fact]
    public async Task AGuardianAsksAboutAReport_AndEveryoneElseWhoAsksLandsInTheSameConversation()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        Assert.True(IsNull(await GetAsync(father, MyReport(r.World.Student, report)), "discussionId"));

        JsonElement opened = await ReadAsync(TryAskAsync(father, report, "كيف نساعده؟"), HttpStatusCode.Created);

        Assert.Equal(("ReportDiscussion", "WaitingForSupervisor"), (Text(opened, "kind"), Text(opened, "status")));
        JsonElement about = opened.GetProperty("reportDiscussion");
        Assert.Equal((Id(report), Today, Today), (about.GetProperty("reportId").GetGuid(), Text(about, "firstDay"), Text(about, "lastDay")));
        Assert.Contains(Today, Text(opened, "title"), StringComparison.Ordinal);
        Assert.Equal(Id(opened), Id(await ReadAsync(TryAskAsync(aunt, report, "ومتى التالي؟"))));

        // The answer of a Supervisor from the report is a message there too.
        JsonElement answered = await ReadAsync(TryAskAsync(r.Huda, report, "اقرؤوا معه كل مساء."));
        Assert.Equal((Id(opened), "WaitingForGuardian"), (Id(answered), Text(answered, "status")));
        Assert.Equal(["كيف نساعده؟", "ومتى التالي؟", "اقرؤوا معه كل مساء."], answered.GetProperty("messages").EnumerateArray().Select(m => Text(m, "text")!));
        Assert.Equal(Id(opened), Id(Assert.Single(await ItemsAsync(r.Huda, $"{Conversations}/branches/{Riyadh}/inbox"))));

        // The report leads to it, but not for a care team member, who takes no part.
        Assert.Equal(Id(opened), (await GetAsync(father, MyReport(r.World.Student, report))).GetProperty("discussionId").GetGuid());
        Assert.Equal(Id(opened), (await GetAsync(r.Huda, ReportUrl(report))).GetProperty("discussionId").GetGuid());
        Assert.True(IsNull(await GetAsync(r.Mohamed, ReportUrl(report)), "discussionId"));
        Assert.Equal(HttpStatusCode.NotFound, (await TryGetAsync(r.Mohamed, $"{Conversations}/{Id(opened)}")).StatusCode);

        // It says what this student works on, so it goes to no other one.
        Assert.Empty(await ListAsync(r.World.Layla, $"{Conversations}/{Id(opened)}/move/candidates"));
    }

    [Fact]
    public async Task OnlyAGuardianAndASupervisor_OpenOne_AndOnlyOfAPublishedReport()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement draft = await ReadAsync(TryCommentAsync(r.Huda, await CreateAsync(r.Huda, r.Iep), Letter));

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.not_published", TryAskAsync(supervisor, draft));
        }

        await AssertRefusedAsync(HttpStatusCode.Forbidden, NotAllowed, TryAskAsync(r.Mohamed, draft));
        foreach (HttpClient other in new[] { father, sara, r.World.Ahmed, r.World.Omar })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.report_not_found", TryAskAsync(other, draft));
        }

        await ReadAsync(TryPublishAsync(r.Huda, draft));
        foreach (HttpClient reader in new[] { r.Mohamed, sara, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, NotAllowed, TryAskAsync(reader, draft));
        }

        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.report_not_found", TryAskAsync(r.World.Omar, draft));
        await AssertInvalidAsync(TryAskAsync(r.Huda, draft, " "), "message");

        // The Head Supervisor opens it, and the guardians are told of the message.
        JsonElement opened = await ReadAsync(TryAskAsync(r.World.Layla, draft), HttpStatusCode.Created);
        Assert.Equal("WaitingForGuardian", Text(opened, "status"));
        await DrainOutboxAsync();
        Assert.Single(await ToldAsync(father, "conversations.message_posted"));
    }

    [Fact]
    public async Task TwoWhoOpenItAtTheSameTime_EndInOne_AndAHiddenOneIsNotOpenedAgain()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);

        HttpResponseMessage[] answers = await Task.WhenAll(TryAskAsync(father, report), TryAskAsync(r.Huda, report), TryAskAsync(r.World.Layla, report));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(a => a.StatusCode).Order());
        JsonElement only = Assert.Single(await ItemsAsync(r.Huda, $"{Conversations}/branches/{Riyadh}/inbox"));
        Assert.Equal(3, (await GetAsync(r.Huda, $"{Conversations}/{Id(only)}")).GetProperty("messages").GetArrayLength());

        await SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(only)}/hide", new { reason = "سبب" }, HttpStatusCode.NoContent);
        Assert.True(IsNull(await GetAsync(father, MyReport(r.World.Student, report)), "discussionId"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryAskAsync(father, report));
    }

    /// <summary>With one Complete session today.</summary>
    private async Task<Recording> PublishableAsync()
    {
        Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        return r;
    }

    private static Task<HttpResponseMessage> TryAskAsync(HttpClient client, JsonElement report, string message = "رسالة") =>
        SendVersionedAsync(client, HttpMethod.Post, $"{Conversations}/report-discussions", new { reportId = Id(report), message }, null);
}
