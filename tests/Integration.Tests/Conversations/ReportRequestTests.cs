using System.Net;
using System.Text.Json;
using Integration.Tests.Configuration;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>masara_docs issue 109: a guardian asks for a progress report.</summary>
public sealed class ReportRequestTests(ApiFactory factory) : LiveTestBase(factory)
{
    internal static Task<JsonElement> RequestAsync(HttpClient client, Guid studentId, string? note = null, HttpStatusCode expected = HttpStatusCode.Created) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Conversations}/report-requests", new { studentId, note }, expected);

    [Fact]
    public async Task AGuardianAsksForAReport_WithOrWithoutANote_AndItWaitsInTheBranchInbox()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();

        JsonElement without = await RequestAsync(khaled, w.Student);
        JsonElement with = await RequestAsync(await w.HindAsync(), w.Student, " قبل موعد الطبيب ");

        Assert.All([without, with], r => Assert.Equal(("ReportRequest", "WaitingForSupervisor"), (Text(r, "kind"), Text(r, "status"))));
        Assert.Empty(Messages(without));
        Assert.Equal("قبل موعد الطبيب", Text(Assert.Single(Messages(with)), "text"));
        Assert.Equal($"طلب تقرير · Report request · {InDays(0)}", Text(without, "title"));

        JsonElement[] inbox = await BranchInboxAsync(await w.HudaAsync(), Riyadh);
        Assert.Equal([Id(with), Id(without)], inbox.Select(Id));
        Assert.All(inbox, i => Assert.Equal(("ReportRequest", "WaitingForSupervisor"), (Text(i, "kind"), Text(i, "status"))));
        Assert.Equal([Id(with), Id(without)], (await MyConversationsAsync(khaled)).Select(Id));

        // There is no limit, also while the others are open.
        await RequestAsync(khaled, w.Student);
        Assert.Equal(3, (await BranchInboxAsync(await w.LaylaAsync(), Riyadh)).Length);
    }

    [Fact]
    public async Task OnlyAGuardianWithAccess_AsksForTheirOwnChild()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);

        foreach ((HttpClient outsider, Guid student) in new[]
        {
            (await w.MaryamAsync(), w.Student), (await w.KhaledAsync(), w.OtherStudent), (await w.AhmedAsync(), w.Student),
        })
        {
            Assert.Equal("conversations.questions.student_not_found", Text(await RequestAsync(outsider, student, expected: HttpStatusCode.NotFound), "code"));
        }

        foreach (HttpClient staff in new[] { await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.HudaAsync(), await w.LaylaAsync() })
        {
            await RequestAsync(staff, w.Student, expected: HttpStatusCode.Forbidden);
        }

        await RequestAsync(await w.KhaledAsync(), Guid.Empty, expected: HttpStatusCode.BadRequest);
        await RequestAsync(await w.KhaledAsync(), w.Student, new string('ا', 4001), HttpStatusCode.BadRequest);
        Assert.Empty(await BranchInboxAsync(await w.HudaAsync(), Riyadh));
    }

    /// <summary>Without a message there is still something to tell: the request itself.</summary>
    [Fact]
    public async Task TheSupervisorsOfTheBranch_AreToldOfARequestWithoutANote_LikeOfAMessage()
    {
        using ConversationWorld w = await WorldAsync();
        await using LiveClient live = await ConnectAsync(await w.HudaAsync());
        Guid id = Id(await RequestAsync(await w.KhaledAsync(), w.Student));

        Assert.Equal(id, (await live.SkipToAsync("conversationOpened")).Guid("conversationId"));
        await Factory.ProcessOutboxAsync();
        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync() })
        {
            Assert.Equal([false], await HandledAsync(supervisor, id));
        }

        foreach (HttpClient other in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.LaylaAsync() })
        {
            Assert.Empty(await ToldAsync(other));
        }

        // The answer deals with it for every Supervisor.
        await WriteAsync(await w.OmarAsync(), id, "سيصلكم التقرير في موعده.");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([true], await HandledAsync(await w.HudaAsync(), id));
        JsonElement answered = await ReadConversationAsync(await w.KhaledAsync(), id);
        Assert.Equal("WaitingForGuardian", Text(answered, "status"));
        Assert.Single(await ToldAsync(await w.KhaledAsync()));

        // A message is an answer by itself: it links no report and makes none.
        Assert.Empty(answered.GetProperty("lines").EnumerateArray());
        Assert.Equal(0L, await Factory.ScalarAsync<long>("select count(*) from iep.progress_reports"));
    }

    [Fact]
    public async Task TheHeadSupervisor_AnswersWithAMessage_InEveryBranch()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();

        foreach (Guid student in new[] { w.Student, await w.AddKhaledsNephewInJeddahAsync() })
        {
            Guid id = Id(await RequestAsync(khaled, student));
            await WriteAsync(await w.LaylaAsync(), id, "سيصلكم التقرير في موعده.");
            Assert.Equal("WaitingForGuardian", Text(await ReadConversationAsync(khaled, id), "status"));
        }
    }

    [Fact]
    public async Task ANote_IsToldOnce_AsAnyMessage()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await RequestAsync(await w.KhaledAsync(), w.Student, "ملاحظة"));

        await Factory.ProcessOutboxAsync();

        Assert.Single(await HandledAsync(await w.HudaAsync(), id));
    }

    /// <summary>For a request that was made for the wrong child.</summary>
    [Fact]
    public async Task ARequestWithoutAMessage_IsMovedToAnotherStudent()
    {
        using ConversationWorld w = await WorldAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await RequestAsync(await w.KhaledAsync(), w.Student));

        await MoveAsync(await w.LaylaAsync(), id, nephew);

        Assert.Equal([id], (await BranchInboxAsync(await w.ReemAsync(), Jeddah)).Select(Id));
    }

    /// <summary>Khaled has another child here, so that he still signs in.</summary>
    [Fact]
    public async Task WhileTheStudentIsSuspended_NobodyAsksForAReport_AndNobodyAnswersARequest()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await RequestAsync(khaled, w.Student));
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);

        Assert.Equal("conversations.questions.student_not_found", Text(await RequestAsync(khaled, w.Student, expected: HttpStatusCode.NotFound), "code"));
        await ReadConversationAsync(khaled, id, HttpStatusCode.NotFound);
        Assert.Equal("conversations.conversations.student_suspended", Text(await WriteAsync(await w.HudaAsync(), id, "رد", HttpStatusCode.Conflict), "code"));
        await RequestAsync(khaled, nephew);

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        await RequestAsync(khaled, w.Student);
        await WriteAsync(await w.HudaAsync(), id, "رد");
    }

    /// <summary>Huda is a guardian of the student too, and is told of the request as the Supervisor that she is.</summary>
    [Fact]
    public async Task WhileTheGuardianPortalIsClosed_NobodyAsksForAReport_AndTheSupervisorsAreToldOfOneFromJustBefore()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        Guid id = Id(await RequestAsync(await w.KhaledAsync(), w.Student));
        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HudaAsync() })
        {
            Assert.Equal(GuardianPortal.Closed, Text(await RequestAsync(guardian, w.Student, expected: HttpStatusCode.Forbidden), "code"));
        }

        JsonElement told = Assert.Single(await ToldAsync(await w.HudaAsync()));
        Assert.Equal(($"/conversations/{id}", "staff"), (Text(told, "link"), Text(told, "portal")));
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");

        await GuardianPortal.OpenAsync(await w.LaylaAsync());
        await RequestAsync(await w.KhaledAsync(), w.Student);
    }
}
