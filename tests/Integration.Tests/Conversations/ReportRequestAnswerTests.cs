using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Configuration;
using Integration.Tests.Iep;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>masara_docs issue 109: a Supervisor answers a report request with a progress report, with the people of the tests of the reports.</summary>
public sealed class ReportRequestAnswerTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Conversations = "/api/v1/conversations";
    private const string Codes = "conversations.report_requests";
    private const string Suspended = "conversations.conversations.student_suspended";
    private const string MessagePosted = "conversations.message_posted";
    private const string ReportReady = "conversations.requested_report_ready";
    private const string IepsHandler = "Iep.Application.Features.Reports.ReportPublishedNotification";
    private const string ConversationsHandler = "Conversations.Application.BranchInbox.RequestedReportPublishedHandler";

    [Fact]
    public async Task ASupervisorLinksAPublishedReport_AndTheGuardianIsToldAndOpensIt()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student);
        await DrainOutboxAsync();
        Factory.Console.Clear();
        await using LiveClient live = await LiveClient.ConnectAsync(father);

        JsonElement line = await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);

        Assert.Equal(("ReportLinked", true, false), (Text(line, "kind"), IsNull(line, "person"), IsNull(line, "by")));
        AssertLinks(line, report, isWithdrawn: false);
        Assert.Equal(Id(request), (await live.SkipToAsync("reportsChanged")).Guid("conversationId"));
        JsonElement read = await ReadRequestAsync(father, request);
        Assert.Equal("WaitingForGuardian", Text(read, "status"));
        Assert.Empty(read.GetProperty("messages").EnumerateArray());
        JsonElement shown = LinkIn(read);
        Assert.Equal(Text(line, "id"), Text(shown, "id"));
        AssertLinks(shown, report, isWithdrawn: false);
        Guid leadsTo = shown.GetProperty("report").GetProperty("reportId").GetGuid();
        Assert.Equal(Id(report), Id(await GetAsync(father, $"{MyReports(r.World.Student)}/{leadsTo}")));

        await DrainOutboxAsync();
        foreach (HttpClient guardian in new[] { father, aunt })
        {
            JsonElement told = Assert.Single(await ToldAsync(guardian, ReportReady));
            Assert.Equal(
                ($"/conversations/{Id(request)}", "التقرير المطلوب جاهز", "The requested report is ready"),
                (Text(told, "link"), Text(told, "titleAr"), Text(told, "titleEn")));
            Assert.Contains("سالم", Text(told, "bodyAr"), StringComparison.Ordinal);
            Assert.Empty(await ToldAsync(guardian, MessagePosted));
        }

        // Out of the app there is only a link, and the Supervisors are told of no answer of their own.
        string[] outside = SentOutside();
        Assert.Equal(2, outside.Length);
        Assert.All(
            outside, sent => Assert.EndsWith($"| مسارة | http://localhost:4200/conversations/{Id(request)}", sent.TrimEnd(), StringComparison.Ordinal));
        Assert.Empty(await ToldAsync(r.Huda, ReportReady));
        Assert.All(await ToldAsync(r.Huda, MessagePosted), told => Assert.False(IsNull(told, "handledAt")));

        // Who opens the conversation has read what they were told of it.
        await SendAsync(father, HttpMethod.Post, $"{Conversations}/{Id(request)}/read", new { }, HttpStatusCode.NoContent);
        await DrainOutboxAsync();
        Assert.False(IsNull(Assert.Single(await ToldAsync(father, ReportReady)), "readAt"));
        Assert.True(IsNull(Assert.Single(await ToldAsync(aunt, ReportReady)), "readAt"));
    }

    [Fact]
    public async Task OnlyASupervisorOfTheStudent_Links_AndOnlyAPublishedReportOfThatStudent_Once()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement draft = await CreateAsync(r.Huda, r.Iep);
        JsonElement withdrawn = await PublishAsync(r.Huda, r.Iep);
        await ReadAsync(TryWithdrawAsync(r.Huda, withdrawn));
        JsonElement report = await PublishAsync(r.Huda, r.Iep);

        foreach (HttpClient reader in new[] { father, sara, r.World.Ahmed })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.answering_not_allowed", TryLinkAsync(reader, request, report));
        }

        foreach (HttpClient outsider in new[] { r.Mohamed, r.World.Omar })
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryLinkAsync(outsider, request, report));
        }

        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.not_published", TryLinkAsync(r.Huda, request, draft));
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.report_withdrawn", TryLinkAsync(r.Huda, request, withdrawn));
        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.report_not_found", TryLinkAsync(r.Huda, request, request));

        JsonElement discussion = await ReadAsync(
            father.PostAsJsonAsync(TestApi.Url($"{Conversations}/report-discussions"), new { reportId = Id(report), message = "سؤال" }), HttpStatusCode.Created);
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.not_a_request", TryLinkAsync(r.Huda, discussion, report));
        Assert.Equal("WaitingForSupervisor", Text(await ReadRequestAsync(father, request), "status"));

        // The Head Supervisor does, in any branch. Of two at once, one is refused.
        HttpResponseMessage[] answers = await Task.WhenAll(TryLinkAsync(r.World.Layla, request, report), TryLinkAsync(r.Huda, request, report));
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.already_linked", TryLinkAsync(r.Huda, request, report));

        // A request can have several reports, and a report several requests.
        await ReadAsync(TryLinkAsync(r.Huda, request, await PublishAsync(r.Huda, r.Iep)), HttpStatusCode.Created);
        Assert.Equal(2, LinksIn(await ReadRequestAsync(father, request)).Length);
        await ReadAsync(TryLinkAsync(r.Huda, await RequestAsync(father, r.World.Student), report), HttpStatusCode.Created);
    }

    [Fact]
    public async Task AReportOfAnotherStudent_IsNotLinked_AndARequestWithALink_IsNotMoved()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement his = await RequestAsync(father, r.World.Student);
        Guid sister = await SisterAsync(r, his);
        JsonElement hers = await RequestAsync(father, sister);

        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.report_not_found", TryLinkAsync(r.Huda, hers, report));

        Assert.Single(await ListAsync(r.World.Layla, $"{Conversations}/{Id(his)}/move/candidates"));
        await ReadAsync(TryLinkAsync(r.Huda, his, report), HttpStatusCode.Created);
        Assert.Empty(await ListAsync(r.World.Layla, $"{Conversations}/{Id(his)}/move/candidates"));
    }

    [Fact]
    public async Task TheLine_LeadsToTheNewestVersion_AndSaysThatTheReportWasWithdrawn()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student, "ملاحظة");
        JsonElement first = await PublishAsync(r.Huda, r.Iep);
        await ReadAsync(TryLinkAsync(r.Huda, request, first), HttpStatusCode.Created);

        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created)));
        AssertLinks(LinkIn(await ReadRequestAsync(father, request)), next, isWithdrawn: false);
        await AssertRefusedAsync(HttpStatusCode.Conflict, $"{Codes}.already_linked", TryLinkAsync(r.Huda, request, next));

        await ReadAsync(TryWithdrawAsync(r.Huda, next));
        await DrainOutboxAsync();

        // The request goes on as it was: only the report cannot be opened.
        JsonElement read = await ReadRequestAsync(father, request);
        AssertLinks(LinkIn(read), next, isWithdrawn: true);
        Assert.Equal(("WaitingForGuardian", true), (Text(read, "status"), Is(read, "canWrite")));
        Assert.Equal(HttpStatusCode.NotFound, (await TryGetAsync(father, MyReport(r.World.Student, next))).StatusCode);
        await ReadAsync(father.PostAsJsonAsync(TestApi.Url($"{Conversations}/{Id(request)}/messages"), new { text = "ومتى التالي؟" }), HttpStatusCode.Created);
        Assert.Equal("WaitingForSupervisor", Text(await ReadRequestAsync(father, request), "status"));
    }

    [Fact]
    public async Task InAClosedRequest_TheLinkIsAdded_AndItStaysClosed_AndAHiddenOneTakesNone()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student);
        await SendAsync(r.Huda, HttpMethod.Post, $"{Conversations}/{Id(request)}/close", null, HttpStatusCode.NoContent);

        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);

        JsonElement read = await ReadRequestAsync(father, request);
        Assert.Equal("Closed", Text(read, "status"));
        LinkIn(read);

        await SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(request)}/hide", new { reason = "سبب" }, HttpStatusCode.NoContent);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryLinkAsync(r.Huda, request, report));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "conversations.history.already_hidden", TryLinkAsync(r.World.Layla, request, report));
    }

    /// <summary>The Head Supervisor is told of what comes in a conversation once they answered in it, also when the answer was a report.</summary>
    [Fact]
    public async Task TheHeadSupervisorWhoLinkedAReport_IsToldOfTheNextMessage()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student, "ملاحظة");
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(r.World.Layla, MessagePosted));

        await ReadAsync(TryLinkAsync(r.World.Layla, request, report), HttpStatusCode.Created);
        await ReadAsync(father.PostAsJsonAsync(TestApi.Url($"{Conversations}/{Id(request)}/messages"), new { text = "شكرًا" }), HttpStatusCode.Created);
        await DrainOutboxAsync();

        Assert.Single(await ToldAsync(r.World.Layla, MessagePosted));
    }

    [Fact]
    public async Task ASupervisorRemovesALink_WhateverBecameOfTheReport_AndTheStatusStays()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student);
        await DrainOutboxAsync();
        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);

        await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.answering_not_allowed", TryRemoveAsync(father, request, report));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryRemoveAsync(r.World.Omar, request, report));
        await using (LiveClient live = await LiveClient.ConnectAsync(father))
        {
            await RemoveAsync(r.World.Layla, request, report);
            Assert.Equal(Id(request), (await live.SkipToAsync("reportsChanged")).Guid("conversationId"));
        }

        JsonElement read = await ReadRequestAsync(father, request);
        Assert.Empty(LinksIn(read));
        Assert.Equal("WaitingForGuardian", Text(read, "status"));
        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.link_not_found", TryRemoveAsync(r.Huda, request, report));

        // It was gone before anybody was told of it.
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(father, ReportReady));

        // It can be linked again, and is removed by any of its versions, also after it was withdrawn.
        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, report), HttpStatusCode.Created)));
        await ReadAsync(TryWithdrawAsync(r.Huda, next));
        await RemoveAsync(r.Huda, request, next);
        Assert.Empty(LinksIn(await ReadRequestAsync(father, request)));
    }

    /// <summary>Whether the report itself was opened makes no difference: it is an answer in the conversation, like a message.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("ملاحظة")]
    public async Task ALinkedReport_IsNewForEachGuardian_UntilThatOneReadsTheRequest(string? note)
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        await GetAsync(father, MyReport(r.World.Student, report));
        JsonElement request = await RequestAsync(father, r.World.Student, note);
        await ReadUpToTheEndAsync();
        Assert.Empty(await UnopenedAsync(father));

        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        Assert.Equal([Id(request)], await UnopenedAsync(father));

        await ReadUpToTheEndAsync();
        Assert.Empty(await UnopenedAsync(father));
        Assert.Equal([Id(request)], await UnopenedAsync(aunt));

        // The next one is new again.
        await ReadAsync(TryLinkAsync(r.Huda, request, await PublishAsync(r.Huda, r.Iep)), HttpStatusCode.Created);
        Assert.Equal([Id(request)], await UnopenedAsync(father));
        await ReadUpToTheEndAsync();
        Assert.Empty(await UnopenedAsync(father));

        async Task ReadUpToTheEndAsync()
        {
            JsonElement[] messages = [.. (await ReadRequestAsync(father, request)).GetProperty("messages").EnumerateArray()];
            Guid? messageId = messages.Length == 0 ? null : Id(messages[^1]);
            await SendAsync(father, HttpMethod.Post, $"{Conversations}/{Id(request)}/read", new { messageId }, HttpStatusCode.NoContent);
        }
    }

    /// <summary>The home page of a guardian has a line for a conversation only when it holds a new message.</summary>
    [Fact]
    public async Task ALinkedReport_IsNoNewMessage_AndAMessageOfTheSupervisorIs()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student, "ملاحظة");
        await ReadAsync(TryLinkAsync(r.Huda, request, await PublishAsync(r.Huda, r.Iep)), HttpStatusCode.Created);
        Assert.False(await HasNewMessageAsync());

        await ReadAsync(r.Huda.PostAsJsonAsync(TestApi.Url($"{Conversations}/{Id(request)}/messages"), new { text = "رد هدى" }), HttpStatusCode.Created);
        Assert.True(await HasNewMessageAsync());

        async Task<bool> HasNewMessageAsync() => Is(Assert.Single(await ListAsync(father, $"{Conversations}/mine/unopened")), "hasNewMessage");
    }

    [Fact]
    public async Task ARemovedReport_IsNotNew()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student);
        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        Assert.Equal([Id(request)], await UnopenedAsync(father));

        await RemoveAsync(r.Huda, request, report);

        Assert.Empty(await UnopenedAsync(father));
    }

    [Fact]
    public async Task RemovingALink_LeavesAnEntryInTheAudit_WithWhoWhenAndWhichReport()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement line = await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        string audit = $"{Conversations}/{Id(request)}/audit";
        Assert.Empty(await ListAsync(r.Huda, audit));
        DateTimeOffset before = Factory.Clock.GetUtcNow().AddSeconds(-1);

        await RemoveAsync(r.Huda, request, report);
        // What is refused leaves nothing.
        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.link_not_found", TryRemoveAsync(r.Huda, request, report));

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            JsonElement entry = Assert.Single(await ListAsync(supervisor, audit));
            Assert.Equal(("ReportRemoved", ""), (Text(entry, "action"), Text(entry, "oldText")));
            Assert.Equal(line.GetProperty("by").GetProperty("userId").GetGuid(), entry.GetProperty("by").GetProperty("userId").GetGuid());
            Assert.InRange(entry.GetProperty("at").GetDateTimeOffset(), before, Factory.Clock.GetUtcNow().AddSeconds(1));
            JsonElement about = entry.GetProperty("report");
            Assert.Equal((Id(report), Today, Today), (about.GetProperty("reportId").GetGuid(), Text(about, "firstDay"), Text(about, "lastDay")));
            foreach (string none in new[] { "messageId", "newText", "reason", "fromStudent", "toStudent" })
            {
                Assert.True(IsNull(entry, none));
            }
        }

        await AssertRefusedAsync(HttpStatusCode.Forbidden, "conversations.audit.not_allowed", TryGetAsync(father, audit));

        // Each removal has an entry of its own.
        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        await RemoveAsync(r.World.Layla, request, report);
        Assert.Equal(2, (await ListAsync(r.Huda, audit)).Length);
    }

    [Fact]
    public async Task ADraftMadeFromTheRequest_IsInTheRequestOnceItIsPublished()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement discarded = await ReadAsync(TryCreateForAsync(r.Huda, r.Iep, Id(request)), HttpStatusCode.Created);
        await ReadAsync(TryDiscardAsync(r.Huda, discarded, "سبب"));

        // The Head Supervisor makes it and a Supervisor publishes it, who answers so.
        JsonElement draft = await ReadAsync(TryCreateForAsync(r.World.Layla, r.Iep, Id(request)), HttpStatusCode.Created);
        Assert.Equal(Id(request), draft.GetProperty("reportRequestId").GetGuid());
        Assert.True(IsNull(await GetAsync(r.Mohamed, ReportUrl(draft)), "reportRequestId"));
        await DrainOutboxAsync();
        JsonElement waiting = await ReadRequestAsync(father, request);
        Assert.Equal("WaitingForSupervisor", Text(waiting, "status"));
        Assert.Empty(LinksIn(waiting));

        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));
        await DrainOutboxAsync();

        JsonElement answered = await ReadRequestAsync(father, request);
        Assert.Equal("WaitingForGuardian", Text(answered, "status"));
        JsonElement line = LinkIn(answered);
        AssertLinks(line, report, isWithdrawn: false);
        Assert.Equal(report.GetProperty("published").GetProperty("by").GetProperty("id").GetGuid(), line.GetProperty("by").GetProperty("userId").GetGuid());
        Assert.Single(await ToldAsync(father, ReportReady));

        // It stays out once it was removed, also when a new version is published.
        await RemoveAsync(r.Huda, request, report);
        await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, report), HttpStatusCode.Created)));
        await DrainOutboxAsync();
        Assert.Empty(LinksIn(await ReadRequestAsync(father, request)));
    }

    [Fact]
    public async Task ADraft_IsMadeOnlyForARequestAboutThisStudent()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        Guid sister = await SisterAsync(r, request);
        JsonElement hers = await RequestAsync(father, sister);
        JsonElement hidden = await RequestAsync(father, r.World.Student);
        await SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(hidden)}/hide", new { reason = "سبب" }, HttpStatusCode.NoContent);
        JsonElement question = await ReadAsync(
            father.PostAsJsonAsync(TestApi.Url($"{Conversations}/questions"), new { studentId = r.World.Student, title = "سؤال", message = "سؤال" }), HttpStatusCode.Created);

        foreach (Guid other in new[] { Id(hers), Id(hidden), Id(question), Guid.CreateVersion7() })
        {
            await AssertRefusedAsync(HttpStatusCode.BadRequest, "iep.reports.request_not_offered", TryCreateForAsync(r.Huda, r.Iep, other));
        }

        await AssertRefusedAsync(HttpStatusCode.Forbidden, "iep.ieps.supervisor_only", TryCreateForAsync(r.Mohamed, r.Iep, Id(request)));
    }

    /// <summary>What becomes of the request, or of the report, before the publishing is told.</summary>
    [Fact]
    public async Task ThePublishedReport_IsNotPutInARequestThatWasMovedOrHidden_NorOnceItIsWithdrawn()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement moved = await RequestAsync(father, r.World.Student);
        JsonElement hidden = await RequestAsync(father, r.World.Student);
        JsonElement kept = await RequestAsync(father, r.World.Student);
        Guid sister = await SisterAsync(r, moved);
        await PublishForAsync(r, moved);
        await PublishForAsync(r, hidden);
        await ReadAsync(TryWithdrawAsync(r.Huda, await PublishForAsync(r, kept)));
        await SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(moved)}/move", new { studentId = sister, reason = "سبب" }, HttpStatusCode.NoContent);
        await SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(hidden)}/hide", new { reason = "سبب" }, HttpStatusCode.NoContent);

        await DrainOutboxAsync();

        foreach (JsonElement request in new[] { moved, hidden, kept })
        {
            JsonElement read = await ReadRequestAsync(r.World.Layla, request);
            Assert.Equal("WaitingForSupervisor", Text(read, "status"));
            Assert.Empty(LinksIn(read));
        }

        // The two that are still published are told as any other report.
        Assert.Equal(2, (await ToldAsync(father, PublishedKey)).Length);
        Assert.Empty(await ToldAsync(father, ReportReady));
    }

    /// <summary>The two modules handle the publishing on their own, in any order, and every event can come again.</summary>
    [Theory]
    [InlineData(IepsHandler, false)]
    [InlineData(ConversationsHandler, false)]
    [InlineData(IepsHandler, true)]
    [InlineData(ConversationsHandler, true)]
    public async Task AReportForARequest_IsToldOnce_WhicheverModuleIsLast_AlsoWhenTheRequestWasHiddenBeforeThePublishing(string last, bool isHidden)
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement draft = await DraftForAsync(r, request);
        if (isHidden)
        {
            await SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(request)}/hide", new { reason = "سبب" }, HttpStatusCode.NoContent);
        }

        await DrainOutboxAsync();
        Factory.Console.Clear();
        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, draft));

        // The last one is passed over at first, as if it had handled the event already.
        Assert.Equal(1, await Factory.ExecuteAsync(
            """
            insert into shared.inbox_messages (event_id, handler_name, processed_utc)
            select (content ->> 'eventId')::uuid, @last, now()
            from shared.outbox_messages where processed_utc is null and type like 'Iep.Contracts.Reports.ProgressReportPublished,%'
            """, ("last", last)));
        await DrainOutboxAsync();
        Assert.Equal(1, await Factory.ExecuteAsync("delete from shared.inbox_messages where handler_name = @last", ("last", last)));
        await HandleAgainAsync();
        await HandleAgainAsync();

        (string told, string other, string link) = isHidden
            ? (PublishedKey, ReportReady, $"/my-children/{r.World.Student}/iep/reports/{Id(report)}")
            : (ReportReady, PublishedKey, $"/conversations/{Id(request)}");
        foreach (HttpClient guardian in new[] { father, aunt })
        {
            Assert.Equal(link, Text(Assert.Single(await ToldAsync(guardian, told)), "link"));
            Assert.Empty(await ToldAsync(guardian, other));
            Assert.Empty(await ToldAsync(guardian, MessagePosted));
        }

        Assert.Equal(2, SentOutside().Length);

        async Task HandleAgainAsync()
        {
            await Factory.ExecuteAsync("""
                update shared.outbox_messages set processed_utc = null, next_attempt_utc = occurred_utc
                where type like '%.ProgressReportPublished,%' or type like '%.ReportLinkedToRequest,%' or type like '%.RequestedReportNotTold,%'
                """);
            await DrainOutboxAsync();
        }
    }

    /// <summary>After the publishing put the report in the request, and before anybody is told of it there.</summary>
    [Theory]
    [InlineData("remove", 1)]
    [InlineData("hide", 1)]
    [InlineData("withdraw", 0)]
    public async Task AReportThatIsOutOfTheRequestBeforeItIsTold_IsToldAsAnyOther_AndAWithdrawnOneIsNot(string change, int told)
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement draft = await DraftForAsync(r, request);
        await DrainOutboxAsync();
        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, draft));
        await Factory.ProcessOutboxAsync();
        LinkIn(await ReadRequestAsync(r.Huda, request));
        Assert.Empty(await ToldAsync(father, ReportReady));

        await (change switch
        {
            "remove" => RemoveAsync(r.Huda, request, report),
            "hide" => SendAsync(r.World.Layla, HttpMethod.Post, $"{Conversations}/{Id(request)}/hide", new { reason = "سبب" }, HttpStatusCode.NoContent),
            _ => ReadAsync(TryWithdrawAsync(r.Huda, report)),
        });
        await DrainOutboxAsync();

        Assert.Equal(told, (await ToldAsync(father, PublishedKey)).Length);
        Assert.Empty(await ToldAsync(father, ReportReady));
    }

    /// <summary>The publishing did not link the report, and the linking by hand is told for itself.</summary>
    [Fact]
    public async Task AReportThatIsLinkedByHandBeforeItsPublishingIsHandled_IsToldForBoth()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        await ReadAsync(TryLinkAsync(r.Huda, request, await PublishForAsync(r, request)), HttpStatusCode.Created);

        await DrainOutboxAsync();

        LinkIn(await ReadRequestAsync(father, request));
        Assert.Single(await ToldAsync(father, ReportReady));
        Assert.Single(await ToldAsync(father, PublishedKey));
    }

    [Fact]
    public async Task WhoOpenedTheReportBefore_IsNotTold_AndWhoOpensItAfterwards_HasReadTheMessage()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        JsonElement report = await PublishForAsync(r, await RequestAsync(father, r.World.Student));
        await GetAsync(father, MyReport(r.World.Student, report));
        await DrainOutboxAsync();

        Assert.Empty(await ToldAsync(father, ReportReady));
        Assert.Empty(await ToldAsync(father, PublishedKey));
        Assert.True(IsNull(Assert.Single(await ToldAsync(aunt, ReportReady)), "readAt"));

        await GetAsync(aunt, MyReport(r.World.Student, report));
        await DrainOutboxAsync();
        Assert.False(IsNull(Assert.Single(await ToldAsync(aunt, ReportReady)), "readAt"));
    }

    /// <summary>The linking is news to him, and the report is not: only his first opening of it reads the message.</summary>
    [Fact]
    public async Task WhoOpenedAReportBeforeItWasLinkedByHand_IsTold_AndReadsThatInTheRequest()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        await GetAsync(father, MyReport(r.World.Student, report));
        JsonElement request = await RequestAsync(father, r.World.Student);

        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        await DrainOutboxAsync();
        await GetAsync(father, MyReport(r.World.Student, report));
        await DrainOutboxAsync();

        Assert.True(IsNull(Assert.Single(await ToldAsync(father, ReportReady)), "readAt"));
        Assert.Empty(await ListAsync(father, Unopened));
        Assert.False(Is(Assert.Single(await ListAsync(father, $"{Conversations}/mine/unopened")), "hasNewMessage"));

        await SendAsync(father, HttpMethod.Post, $"{Conversations}/{Id(request)}/read", new { }, HttpStatusCode.NoContent);
        await DrainOutboxAsync();
        Assert.False(IsNull(Assert.Single(await ToldAsync(father, ReportReady)), "readAt"));
    }

    /// <summary>The report is in two requests. What was written beside it is still to read.</summary>
    [Theory]
    [InlineData("withdraw", 0)]
    [InlineData("remove", 1)]
    public async Task WhatEveryoneWasToldOfAReport_IsReadOnceItIsWithdrawn_OrOutOfThatRequest(string change, int unread)
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(r.World.Ahmed, r.World.Student);
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement other = await RequestAsync(father, r.World.Student);
        JsonElement report = await PublishForAsync(r, request);
        await DrainOutboxAsync();
        await ReadAsync(TryLinkAsync(r.Huda, other, report), HttpStatusCode.Created);
        await ReadAsync(r.Huda.PostAsJsonAsync(TestApi.Url($"{Conversations}/{Id(request)}/messages"), new { text = "رد هدى" }), HttpStatusCode.Created);
        await DrainOutboxAsync();
        foreach (HttpClient guardian in new[] { father, aunt })
        {
            Assert.Equal(2, (await UnreadAsync(guardian, ReportReady)).Length);
        }

        await (change == "remove" ? RemoveAsync(r.Huda, request, report) : ReadAsync(TryWithdrawAsync(r.Huda, report)));
        await DrainOutboxAsync();

        foreach (HttpClient guardian in new[] { father, aunt })
        {
            JsonElement[] left = await UnreadAsync(guardian, ReportReady);
            Assert.Equal(unread, left.Length);
            Assert.All(left, told => Assert.Equal($"/conversations/{Id(other)}", Text(told, "link")));
            Assert.Single(await UnreadAsync(guardian, MessagePosted));
        }

        static async Task<JsonElement[]> UnreadAsync(HttpClient client, string key) => [.. (await ToldAsync(client, key)).Where(told => IsNull(told, "readAt"))];
    }

    /// <summary>Nobody is told of a message of their own, but every guardian is told of a published report.</summary>
    [Fact]
    public async Task TheSupervisorWhoPublishesAReportOfTheirOwnChild_IsToldAsAGuardian()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        await FamilyTests.AddGuardianAsync(
            r.World.Ahmed, r.World.Student, new { userId = await HudaIdAsync(), link = new { relation = "Aunt", hasAccess = true } });

        await PublishForAsync(r, await RequestAsync(father, r.World.Student));
        await DrainOutboxAsync();

        Assert.Single(await ToldAsync(r.Huda, ReportReady));
        Assert.Empty(await ToldAsync(r.Huda, PublishedKey));
    }

    [Fact]
    public async Task ANewVersionOfARequestedReport_IsToldAsAnUpdate_AndIsNoSecondAnswer()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement report = await PublishForAsync(r, request);
        await DrainOutboxAsync();

        await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryNewVersionAsync(r.Huda, report), HttpStatusCode.Created)));
        await DrainOutboxAsync();

        LinkIn(await ReadRequestAsync(father, request));
        Assert.Single(await ToldAsync(father, ReportReady));
        Assert.Single(await ToldAsync(father, UpdatedKey));
        Assert.Empty(await ToldAsync(father, PublishedKey));
    }

    /// <summary>A link is written in the conversation like a message, and so is its removal. The Father has another child, so that he still signs in.</summary>
    [Fact]
    public async Task WhileTheStudentIsSuspended_NoReportIsLinkedOrRemoved_AlsoNotByThePublishing()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement other = await PublishAsync(r.Huda, r.Iep);
        JsonElement request = await RequestAsync(father, r.World.Student);
        JsonElement waiting = await RequestAsync(father, r.World.Student);
        await SisterAsync(r, request);
        await ReadAsync(TryLinkAsync(r.Huda, request, report), HttpStatusCode.Created);
        JsonElement draft = await ReadAsync(TryCreateForAsync(r.Huda, r.Iep, Id(waiting)), HttpStatusCode.Created);
        JsonElement made = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));

        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();

        foreach (HttpClient supervisor in new[] { r.Huda, r.World.Layla })
        {
            await AssertRefusedAsync(HttpStatusCode.Conflict, Suspended, TryLinkAsync(supervisor, request, other));
            await AssertRefusedAsync(HttpStatusCode.Conflict, Suspended, TryRemoveAsync(supervisor, request, report));
            JsonElement read = await ReadRequestAsync(supervisor, request);
            AssertLinks(LinkIn(read), report, isWithdrawn: false);
            Assert.Equal((true, false), (Is(read, "isStudentSuspended"), Is(read, "canWrite")));
        }

        // Who may not answer at all is told that first.
        await AssertRefusedAsync(HttpStatusCode.Forbidden, $"{Codes}.answering_not_allowed", TryLinkAsync(sara, request, other));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "conversations.conversations.not_found", TryLinkAsync(father, request, other));
        Assert.Empty(LinksIn(await ReadRequestAsync(r.Huda, waiting)));
        Assert.Empty(await UnopenedAsync(father));

        // The report that was made for the request is linked by hand afterwards.
        await Suspending.LiftAsync(r.World.Ahmed, r.World.Student);
        await DrainOutboxAsync();
        Assert.Empty(await ToldAsync(father, ReportReady));
        Assert.Empty(await ToldAsync(father, PublishedKey));
        Assert.Equal("WaitingForSupervisor", Text(await ReadRequestAsync(father, waiting), "status"));
        await ReadAsync(TryLinkAsync(r.Huda, waiting, made), HttpStatusCode.Created);
        await RemoveAsync(r.Huda, request, report);
    }

    /// <summary>Mohamed was added to the request, and is a guardian of the student too.</summary>
    [Fact]
    public async Task WhileTheGuardianPortalIsClosed_AReportIsLinked_AndTheGuardiansFindItOnceItIsOpen()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement request = await RequestAsync(father, r.World.Student);
        await FamilyTests.AddGuardianAsync(
            r.World.Ahmed, r.World.Student, new { userId = r.World.MohamedId, link = new { relation = "Uncle", hasAccess = true } });
        await SendAsync(
            r.Huda, HttpMethod.Post, $"{Conversations}/{Id(request)}/members", new { userId = r.World.MohamedId, permission = "Read" }, HttpStatusCode.Created);
        JsonElement draft = await ReadAsync(TryCreateForAsync(r.Huda, r.Iep, Id(request)), HttpStatusCode.Created);
        await DrainOutboxAsync();
        Factory.Console.Clear();
        await GuardianPortal.CloseAsync(r.World.Layla);

        JsonElement report = await ReadAsync(TryPublishAsync(r.Huda, await ReadAsync(TryCommentAsync(r.Huda, draft, Letter))));
        await DrainOutboxAsync();

        AssertLinks(LinkIn(await ReadRequestAsync(r.Huda, request)), report, isWithdrawn: false);
        Assert.Empty(SentOutside());
        await AssertRefusedAsync(HttpStatusCode.Forbidden, GuardianPortal.Closed, TryGetAsync(father, $"{Conversations}/{Id(request)}"));
        Assert.Equal("staff", Text(Assert.Single(await ToldAsync(r.Mohamed, ReportReady)), "portal"));

        await GuardianPortal.OpenAsync(r.World.Layla);
        Assert.True(IsNull(Assert.Single(await ToldAsync(father, ReportReady)), "readAt"));
        Assert.Equal([Id(request)], await UnopenedAsync(father));
        Assert.Equal("WaitingForGuardian", Text(await ReadRequestAsync(father, request), "status"));
    }

    /// <summary>With one Complete session today.</summary>
    private async Task<Recording> PublishableAsync()
    {
        Recording r = await RecordingAsync();
        await HoldEachAsync(r.Mohamed, r.Sessions, Score(Own(r.Iep, Looks), 6));
        return r;
    }

    private static Task<JsonElement> RequestAsync(HttpClient guardian, Guid student, string? note = null) => ReadAsync(
        guardian.PostAsJsonAsync(TestApi.Url($"{Conversations}/report-requests"), new { studentId = student, note }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> TryCreateForAsync(HttpClient client, JsonElement iep, Guid reportRequestId) =>
        client.PostAsJsonAsync(TestApi.Url(ReportsOf(iep)), new { firstDay = Today, lastDay = Today, reportRequestId });

    /// <summary>A Draft for this request, ready to publish.</summary>
    private static async Task<JsonElement> DraftForAsync(Recording r, JsonElement request) => await ReadAsync(
        TryCommentAsync(r.Huda, await ReadAsync(TryCreateForAsync(r.Huda, r.Iep, Id(request)), HttpStatusCode.Created), Letter));

    private static async Task<JsonElement> PublishForAsync(Recording r, JsonElement request) =>
        await ReadAsync(TryPublishAsync(r.Huda, await DraftForAsync(r, request)));

    /// <summary>Another child in Riyadh of the guardian who opened this conversation.</summary>
    private async Task<Guid> SisterAsync(Recording r, JsonElement opened)
    {
        Guid sister = await RegisterAsync(r.World.Ahmed, Riyadh, "1800000019");
        Guid userId = opened.GetProperty("openedBy").GetProperty("userId").GetGuid();
        await FamilyTests.AddGuardianAsync(r.World.Ahmed, sister, new { userId, link = new { relation = "Father", hasAccess = true } });
        return sister;
    }

    private static Task<HttpResponseMessage> TryLinkAsync(HttpClient client, JsonElement request, JsonElement report) =>
        client.PostAsJsonAsync(TestApi.Url($"{Conversations}/{Id(request)}/reports"), new { reportId = Id(report) });

    private static Task<HttpResponseMessage> TryRemoveAsync(HttpClient client, JsonElement request, JsonElement report) =>
        client.PostAsync(TestApi.Url($"{Conversations}/{Id(request)}/reports/{Id(report)}/remove"), null);

    private static async Task RemoveAsync(HttpClient client, JsonElement request, JsonElement report) =>
        Assert.Equal(HttpStatusCode.NoContent, (await TryRemoveAsync(client, request, report)).StatusCode);

    private static Task<JsonElement> ReadRequestAsync(HttpClient client, JsonElement request) => GetAsync(client, $"{Conversations}/{Id(request)}");

    /// <summary>The conversations that are new to the guardian.</summary>
    private static async Task<Guid[]> UnopenedAsync(HttpClient guardian) =>
        [.. (await ListAsync(guardian, $"{Conversations}/mine/unopened")).Select(c => c.GetProperty("conversationId").GetGuid())];

    private static JsonElement[] LinksIn(JsonElement conversation) =>
        [.. conversation.GetProperty("lines").EnumerateArray().Where(l => Text(l, "kind") == "ReportLinked")];

    private static JsonElement LinkIn(JsonElement conversation) => Assert.Single(LinksIn(conversation));

    private static void AssertLinks(JsonElement line, JsonElement report, bool isWithdrawn)
    {
        JsonElement about = line.GetProperty("report");
        Assert.Equal(
            (Id(report), Today, Today, isWithdrawn),
            (about.GetProperty("reportId").GetGuid(), Text(about, "firstDay"), Text(about, "lastDay"), Is(about, "isWithdrawn")));
    }
}
