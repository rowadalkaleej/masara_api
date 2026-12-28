using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Erasure;
using Integration.Tests.Iep;
using Integration.Tests.Students;
using Students.Contracts.Erasure;

namespace Integration.Tests.Conversations;

/// <summary>masara_docs issue 101: the one conversation about a published progress report, with the people of the tests of the reports.</summary>
public sealed class ReportDiscussionTests(ApiFactory factory) : ProgressReportTestBase(factory)
{
    private const string Conversations = "/api/v1/conversations";
    private const string Codes = "conversations.report_discussions";
    private const string NotAllowed = $"{Codes}.opening_not_allowed";
    private const string Withdrawn = $"{Codes}.report_withdrawn";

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
    public async Task WhileTheStudentIsSuspended_NoneIsOpened()
    {
        using Recording r = await PublishableAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        await Suspending.SuspendAsync(r.World.Ahmed, r.World.Student);

        await AssertRefusedAsync(HttpStatusCode.Conflict, "conversations.conversations.student_suspended", TryAskAsync(r.Huda, report));

        Assert.Empty(await ItemsAsync(r.Huda, $"{Conversations}/branches/{Riyadh}/inbox"));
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

    [Fact]
    public async Task TheDiscussionGoesOn_WithAnUpdatedVersion_AndLeadsToTheNewest()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement first = await PublishAsync(r.Huda, r.Iep);
        JsonElement opened = await ReadAsync(TryAskAsync(father, first), HttpStatusCode.Created);
        JsonElement draft = await ReadAsync(TryNewVersionAsync(r.Huda, first), HttpStatusCode.Created);
        await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.report_not_found", TryAskAsync(father, draft));
        JsonElement next = await ReadAsync(TryPublishAsync(r.Huda, draft));

        foreach (JsonElement version in new[] { first, next })
        {
            Assert.Equal(Id(opened), Id(await ReadAsync(TryAskAsync(father, version))));
            Assert.Equal(Id(opened), (await GetAsync(father, MyReport(r.World.Student, version))).GetProperty("discussionId").GetGuid());
            Assert.Equal(Id(opened), (await GetAsync(r.Huda, ReportUrl(version))).GetProperty("discussionId").GetGuid());
        }

        JsonElement about = (await GetAsync(father, $"{Conversations}/{Id(opened)}")).GetProperty("reportDiscussion");
        Assert.Equal((Id(next), false), (about.GetProperty("reportId").GetGuid(), Is(about, "isWithdrawn")));
    }

    [Fact]
    public async Task WhenTheReportIsWithdrawn_TheDiscussionCloses_AndIsReadButNotWrittenInByAnyone()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        using HttpClient sara = await SaraAsync();
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        JsonElement opened = await ReadAsync(TryAskAsync(father, report, "كيف نساعده؟"), HttpStatusCode.Created);
        string discussion = $"{Conversations}/{Id(opened)}";
        JsonElement asked = opened.GetProperty("messages")[0];

        await ReadAsync(TryWithdrawAsync(r.Huda, report));

        // Refused from the first moment on, also before the discussion was closed.
        await AssertNobodyWritesAsync();
        await DrainOutboxAsync();
        await AssertNobodyWritesAsync();

        foreach (HttpClient reader in new[] { father, r.Huda })
        {
            JsonElement read = await GetAsync(reader, discussion);
            Assert.Equal(("Closed", false, true), (Text(read, "status"), Is(read, "canWrite"), Is(read.GetProperty("reportDiscussion"), "isWithdrawn")));
            Assert.Equal((Text(opened, "title"), "كيف نساعده؟"), (Text(read, "title"), Text(Assert.Single(read.GetProperty("messages").EnumerateArray().ToArray()), "text")));
        }

        Assert.False(Is(await GetAsync(r.Huda, discussion), "canClose"));

        async Task AssertNobodyWritesAsync()
        {
            foreach (HttpClient writer in new[] { father, r.Huda, r.World.Layla })
            {
                await AssertRefusedAsync(HttpStatusCode.Conflict, Withdrawn, writer.PostAsJsonAsync(TestApi.Url($"{discussion}/messages"), new { text = "رسالة" }));
            }

            await AssertRefusedAsync(
                HttpStatusCode.Conflict, Withdrawn, father.PutAsJsonAsync(TestApi.Url($"{discussion}/messages/{Id(asked)}"), new { text = "كلام آخر" }));
            await AssertRefusedAsync(HttpStatusCode.Conflict, Withdrawn, father.PostAsync(TestApi.Url($"{discussion}/messages/{Id(asked)}/delete"), null));
            await AssertRefusedAsync(HttpStatusCode.NotFound, $"{Codes}.report_not_found", TryAskAsync(father, report));
            await AssertRefusedAsync(HttpStatusCode.Conflict, Withdrawn, TryAskAsync(r.Huda, report));
            foreach (HttpClient reader in new[] { r.Mohamed, sara })
            {
                await AssertRefusedAsync(HttpStatusCode.Forbidden, NotAllowed, TryAskAsync(reader, report));
            }
        }
    }

    /// <summary>Whichever comes first, no discussion of a withdrawn report is left open.</summary>
    [Fact]
    public async Task AMessageAndTheWithdrawal_InTheSameMoment_LeaveNoOpenDiscussion()
    {
        using Recording r = await PublishableAsync();
        using HttpClient father = await FatherAsync();
        JsonElement asked = await PublishAsync(r.Huda, r.Iep);
        JsonElement unasked = await PublishAsync(r.Huda, r.Iep);
        string discussion = $"{Conversations}/{Id(await ReadAsync(TryAskAsync(father, asked), HttpStatusCode.Created))}";

        HttpResponseMessage[] answers = await Task.WhenAll(
            TryWithdrawAsync(r.Huda, asked), TryWithdrawAsync(r.World.Layla, unasked),
            father.PostAsJsonAsync(TestApi.Url($"{discussion}/messages"), new { text = "رسالة" }), TryAskAsync(father, unasked));
        await DrainOutboxAsync();

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], answers[..2].Select(a => a.StatusCode));
        Assert.Contains(answers[2].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        Assert.Contains(answers[3].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.NotFound });
        JsonElement[] left = await ItemsAsync(r.Huda, $"{Conversations}/branches/{Riyadh}/inbox");
        Assert.Equal(answers[3].StatusCode == HttpStatusCode.Created ? 2 : 1, left.Length);
        Assert.All(left, c => Assert.Equal("Closed", Text(c, "status")));
    }

    /// <summary>The Aunt was taken off Salem, and her account went with another child.</summary>
    [Fact]
    public async Task AGuardianWhoseAccountIsErased_LeavesTheOpeningAndTheirMessages_WithoutAName()
    {
        using Recording r = await PublishableAsync();
        (HttpClient ahmed, Guid salem) = (r.World.Ahmed, r.World.Student);
        using HttpClient father = await FatherAsync();
        using HttpClient aunt = await AuntAsync(ahmed, salem);
        JsonElement report = await PublishAsync(r.Huda, r.Iep);
        await GetAsync(aunt, MyReport(salem, report));
        JsonElement opened = await ReadAsync(TryAskAsync(aunt, report, "كيف نساعده؟"), HttpStatusCode.Created);
        string discussion = $"{Conversations}/{Id(opened)}";
        JsonElement asked = Assert.Single(opened.GetProperty("messages").EnumerateArray().ToArray());
        await SendAsync(aunt, HttpMethod.Put, $"{discussion}/messages/{Id(asked)}", new { text = "كيف نساعده في البيت؟" }, HttpStatusCode.OK);
        JsonElement answer = (await ReadAsync(TryAskAsync(r.Huda, report, "اقرؤوا معه."))).GetProperty("messages").EnumerateArray().Last();
        await SendAsync(aunt, HttpMethod.Post, $"{discussion}/read", new { messageId = Id(answer) }, HttpStatusCode.NoContent);
        Guid auntId = asked.GetProperty("author").GetProperty("userId").GetGuid();
        Assert.NotNull(Text(OpeningOf(await GetAsync(r.Huda, ReportUrl(report))).GetProperty("guardian"), "fullName"));

        Guid other = await RegisterAsync(ahmed, Riyadh, "1800000009");
        await FamilyTests.AddGuardianAsync(ahmed, other, new { userId = auntId, link = new { relation = "Aunt", hasAccess = true } });
        Assert.Equal(HttpStatusCode.NoContent, (await ahmed.DeleteAsync(TestApi.Url($"{Students}/{salem}/parents/{auntId}"))).StatusCode);
        await Factory.Services.EraseAsync(other, ErasureParts.All);
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from identity.users where \"Id\" = @id", ("id", auntId)));

        JsonElement opening = OpeningOf(await GetAsync(r.Huda, ReportUrl(report)));
        Assert.True(IsNull(opening, "guardian") && !IsNull(opening, "openedAt"));
        Assert.True(IsNull((await HistoryAsync(r.Huda, r.Iep)).Single(l => Text(l, "kind") == "ReportOpened"), "by"));

        foreach (HttpClient reader in new[] { r.Huda, father })
        {
            JsonElement read = await GetAsync(reader, discussion);
            JsonElement first = read.GetProperty("messages")[0];
            Assert.True(IsNull(read, "openedBy") && IsNull(first, "author"));
            Assert.Equal(("Guardian", "كيف نساعده في البيت؟"), (Text(first, "authorRole"), Text(first, "text")));
        }

        JsonElement readBy = Assert.Single((await GetAsync(r.Huda, discussion)).GetProperty("messages")[1].GetProperty("readBy").EnumerateArray().ToArray());
        Assert.True(IsNull(readBy, "name") && !IsNull(readBy, "readAt"));
        JsonElement edit = Assert.Single((await GetAsync(r.Huda, $"{discussion}/audit")).EnumerateArray().ToArray());
        Assert.Equal(("Edited", true), (Text(edit, "action"), IsNull(edit, "by")));

        static JsonElement OpeningOf(JsonElement report) => Assert.Single(report.GetProperty("openings").EnumerateArray().ToArray());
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
