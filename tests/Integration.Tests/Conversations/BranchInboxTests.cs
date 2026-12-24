using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>The branch inbox: which staff see and answer a branch's conversations, who is refused, and whose answer a
/// conversation waits for.</summary>
public sealed class BranchInboxTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task EverySupervisorOfTheBranch_SeesTheConversation_AndEitherAnswers()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        HttpClient omar = await w.OmarAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, "الواجبات"));

        foreach (HttpClient supervisor in new[] { huda, omar })
        {
            JsonElement entry = Assert.Single(await BranchInboxAsync(supervisor, Riyadh));
            Assert.Equal(question, Id(entry));
            Assert.Equal("Question", Text(entry, "kind"));
            Assert.Equal("سالم خالد محمد التجريبي", Text(entry.GetProperty("student"), "fullNameAr"));
            Assert.Equal("الواجبات", Text(entry, "title"));
            Assert.Equal("WaitingForSupervisor", Text(entry, "status"));
        }

        // Nobody is assigned: Omar answers, then Huda does too.
        await WriteAsync(omar, question, "رد عمر");
        await WriteAsync(huda, question, "رد هدى");

        JsonElement[] replies = Messages(await ReadConversationAsync(huda, question))[1..];
        Assert.Equal(["omar", "huda"], replies.Select(m => Text(m.GetProperty("author"), "fullName")));
    }

    [Fact]
    public async Task ASupervisorOfAnotherBranch_NeitherSeesNorReadsNorAnswersIt()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient reem = await w.ReemAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        Assert.Empty(await BranchInboxAsync(reem, Jeddah));
        await InboxRefusedAsync(reem, Riyadh);
        await ReadConversationAsync(reem, question, HttpStatusCode.NotFound);
        await WriteAsync(reem, question, "رد", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ASupervisorOfSeveralBranches_HasOneInboxPerBranch()
    {
        using ConversationWorld w = await WorldAsync();
        await w.AddStaffAsync("nasser", ConversationWorld.Supervisor, Riyadh, Jeddah);
        HttpClient nasser = await w.StaffAsync("nasser");
        Guid inJeddah = await w.AddKhaledsNephewInJeddahAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid riyadhs = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid jeddahs = Id(await OpenQuestionAsync(khaled, inJeddah));

        Assert.Equal([riyadhs], (await BranchInboxAsync(nasser, Riyadh)).Select(Id));
        Assert.Equal([jeddahs], (await BranchInboxAsync(nasser, Jeddah)).Select(Id));
        await InboxRefusedAsync(nasser, Dammam);

        // Nasser is signed in to Riyadh, and reads and answers in both.
        await ReadsAndAnswersAsync(nasser, khaled, riyadhs, "رد في الرياض");
        await ReadsAndAnswersAsync(nasser, khaled, jeddahs, "رد في جدة");
    }

    [Fact]
    public async Task TheHeadSupervisor_ReadsAndAnswers_InEveryBranch()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid riyadhs = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid jeddahs = Id(await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync()));

        Assert.Equal([riyadhs], (await BranchInboxAsync(layla, Riyadh)).Select(Id));
        Assert.Equal([jeddahs], (await BranchInboxAsync(layla, Jeddah)).Select(Id));
        Assert.Empty(await BranchInboxAsync(layla, Dammam));
        await ReadsAndAnswersAsync(layla, khaled, riyadhs, "رد ليلى في الرياض");
        await ReadsAndAnswersAsync(layla, khaled, jeddahs, "رد ليلى في جدة");
    }

    [Fact]
    public async Task WhenTheStudentChangesBranch_TheConversationMovesToTheOtherInbox()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);

        // The outbox was not delivered in between: nothing has to catch up.
        HttpClient huda = await w.HudaAsync();
        HttpClient reem = await w.ReemAsync();
        Assert.Empty(await BranchInboxAsync(huda, Riyadh));
        await ReadConversationAsync(huda, question, HttpStatusCode.NotFound);
        Assert.Equal([question], (await BranchInboxAsync(reem, Jeddah)).Select(Id));
        Assert.Equal(Jeddah, (await ReadConversationAsync(reem, question)).GetProperty("branchId").GetGuid());
        await WriteAsync(reem, question, "رد ريم");
    }

    [Fact]
    public async Task StaffWhoTakeNoPart_AreRefused_ThePlatformAdministratorIncluded()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));

        foreach (HttpClient outsider in new[]
        {
            await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.PlatformAdministratorAsync(),
        })
        {
            await InboxRefusedAsync(outsider, Riyadh);
            await ReadConversationAsync(outsider, question, HttpStatusCode.NotFound);
            await WriteAsync(outsider, question, "رد", HttpStatusCode.NotFound);
        }

        // The administrators may open the guardians' list, and it is empty.
        Assert.Empty(await MyConversationsAsync(await w.AhmedAsync()));

        // A guardian has no branch inbox.
        await InboxRefusedAsync(khaled, Riyadh);
        Assert.Single(Messages(await ReadConversationAsync(khaled, question)));
    }

    [Fact]
    public async Task TheStatus_FollowsWhoWroteLast()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient huda = await w.HudaAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        await StatusIsAsync("WaitingForSupervisor");

        await WriteAsync(huda, question, "رد هدى");
        await StatusIsAsync("WaitingForGuardian");

        await WriteAsync(await w.OmarAsync(), question, "إضافة عمر");
        await StatusIsAsync("WaitingForGuardian");

        await WriteAsync(await w.HindAsync(), question, "شكراً");
        await StatusIsAsync("WaitingForSupervisor");

        await WriteAsync(await w.LaylaAsync(), question, "رد ليلى");
        await StatusIsAsync("WaitingForGuardian");

        // A status sent along with a message is not read.
        await SchoolWorld.SendAsync(khaled, HttpMethod.Post, $"{Conversations}/{question}/messages",
            new { text = "سؤال آخر", status = "WaitingForGuardian" }, HttpStatusCode.Created);
        await StatusIsAsync("WaitingForSupervisor");

        async Task StatusIsAsync(string expected)
        {
            Assert.Equal(expected, Text(await ReadConversationAsync(khaled, question), "status"));
            Assert.Equal(expected, Text(Assert.Single(await MyConversationsAsync(khaled)), "status"));
            Assert.Equal(expected, Text(Assert.Single(await BranchInboxAsync(huda, Riyadh)), "status"));
        }
    }

    [Fact]
    public async Task TheLists_ArePaged_NewestMessageFirst()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        List<Guid> opened = [];
        for (int i = 0; i < 3; i++)
        {
            opened.Insert(0, Id(await OpenQuestionAsync(khaled, w.Student, $"سؤال {i}")));
        }

        foreach ((HttpClient client, string list) in new[] { (khaled, "mine"), (await w.HudaAsync(), $"branches/{Riyadh}/inbox") })
        {
            JsonElement first = await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/{list}?page=1&pageSize=2", null, HttpStatusCode.OK);
            JsonElement second = await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/{list}?page=2&pageSize=2", null, HttpStatusCode.OK);
            Assert.Equal(opened, Items(first).Concat(Items(second)).Select(Id));
            Assert.Equal(3, first.GetProperty("totalCount").GetInt32());
        }
    }

    private static async Task ReadsAndAnswersAsync(HttpClient supervisor, HttpClient guardian, Guid question, string answer)
    {
        Assert.Single(Messages(await ReadConversationAsync(supervisor, question)));
        await WriteAsync(supervisor, question, answer);
        Assert.Equal(answer, Text(Messages(await ReadConversationAsync(guardian, question))[1], "text"));
    }

    private static Task<JsonElement> InboxRefusedAsync(HttpClient client, Guid branchId) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Conversations}/branches/{branchId}/inbox", null, HttpStatusCode.NotFound);
}
