using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>The Organization Administrator reads the conversations of every branch with their audit, and does nothing in
/// them.</summary>
public sealed class OrganizationAdministratorTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string OrganizationAdministrator = "company_admin";

    [Fact]
    public async Task TheOrganizationAdministrator_ReadsEveryBranch_WithTheFilesAndTheAudit()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid riyadhs = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid jeddahs = Id(await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync()));

        Assert.Equal([riyadhs], (await BranchInboxAsync(ahmed, Riyadh)).Select(Id));
        Assert.Equal([jeddahs], (await BranchInboxAsync(ahmed, Jeddah)).Select(Id));
        Assert.Empty(await BranchInboxAsync(ahmed, Dammam));

        foreach (Guid id in new[] { riyadhs, jeddahs })
        {
            JsonElement message = await WriteWithFilesAsync(khaled, id, "نص قديم", [TestFile.Pdf()]);
            await EditAsync(khaled, id, Id(message), "نص جديد");

            Assert.Equal("نص جديد", Text(await ReadMessageAsync(ahmed, id, Id(message)), "text"));
            Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(ahmed, id, Id(Attachments(message)[0]))).StatusCode);
            JsonElement entry = Assert.Single((await AuditAsync(ahmed, id)).EnumerateArray());
            Assert.Equal(("Edited", w.KhaledId, "نص قديم", "نص جديد"),
                (Text(entry, "action"), entry.GetProperty("by").GetProperty("userId").GetGuid(), Text(entry, "oldText"), Text(entry, "newText")));
        }

        // Not one of their own children's.
        Assert.Empty(await MyConversationsAsync(ahmed));
    }

    [Theory]
    [InlineData(OrganizationAdministrator, true)]
    [InlineData(ConversationWorld.BranchManager, false)]
    public async Task AddedToAConversationToo_AndWritingInIt_TheyReadTheAuditThere_AsTheirRoleDoes(string role, bool readsAudit)
    {
        using ConversationWorld w = await WorldAsync();
        Guid user = await w.AddStaffAsync("both", "teacher", Riyadh);
        Assert.Equal(HttpStatusCode.Created,
            (await AssignAsync(await w.AhmedAsync(), user, await Factory.RoleIdAsync(role), role == OrganizationAdministrator ? null : Riyadh)).StatusCode);
        await w.JoinCareTeamAsync(w.Student, user);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, user);
        HttpClient both = await w.StaffAsync("both");

        JsonElement message = await WriteAsync(both, id, "نص قديم");
        Assert.Equal("CareTeamMember", Text(message, "authorRole"));
        await EditAsync(both, id, Id(message), "نص جديد");

        Assert.Equal(readsAudit, Flag(await ReadConversationAsync(both, id), "canReadAudit"));
        JsonElement audit = await AuditAsync(both, id, readsAudit ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        if (readsAudit)
        {
            Assert.Equal("نص قديم", Text(Assert.Single(audit.EnumerateArray()), "oldText"));
        }
    }

    [Fact]
    public async Task TheOrganizationAdministrator_StillReads_WhileTheBranchIsDeactivated()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        Assert.Equal([question], (await BranchInboxAsync(ahmed, Riyadh)).Select(Id));
        await ReadConversationAsync(ahmed, question);
        await AuditAsync(ahmed, question);
    }

    [Fact]
    public async Task TheOrganizationAdministrator_ChangesNothing_AndLeavesNoTrace()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        Guid khaleds = Id(Messages(question)[0]);
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");
        string before = (await ReadConversationAsync(await w.HudaAsync(), id)).GetRawText();

        await OpenQuestionAsync(ahmed, w.Student, expected: HttpStatusCode.NotFound);
        foreach (JsonElement refused in new[]
        {
            await WriteAsync(ahmed, id, "رد", HttpStatusCode.Forbidden),
            await WriteWithFilesAsync(ahmed, id, "رد", [TestFile.Pdf()], HttpStatusCode.Forbidden),
            await EditAsync(ahmed, id, khaleds, "تغيير", HttpStatusCode.Forbidden),
            await DeleteAsync(ahmed, id, khaleds, HttpStatusCode.Forbidden),
        })
        {
            Assert.Equal("conversations.conversations.read_only", Text(refused, "code"));
        }

        Assert.Equal("conversations.messages.hiding_not_allowed", Text(await HideAsync(ahmed, id, khaleds, HttpStatusCode.Forbidden), "code"));
        await TypeAsync(ahmed, id, HttpStatusCode.Forbidden);
        await ReadUpToAsync(ahmed, id, khaleds);

        Assert.Equal(before, (await ReadConversationAsync(await w.HudaAsync(), id)).GetRawText());
        Assert.Empty((await AuditAsync(ahmed, id)).EnumerateArray());
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from conversations.read_marks"));
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(ahmed));
    }

    [Fact]
    public async Task AConversation_SaysWhoMayWrite_AndTheOrganizationAdministratorSeesNothingOfWhoIsThere()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid answer = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        await ReadUpToAsync(await w.KhaledAsync(), id, answer);

        foreach ((HttpClient reader, bool writes) in new[]
        {
            (await w.KhaledAsync(), true), (await w.HudaAsync(), true), (await w.LaylaAsync(), true), (await w.AhmedAsync(), false),
        })
        {
            Assert.Equal(writes, (await ReadConversationAsync(reader, id)).GetProperty("canWrite").GetBoolean());
        }

        JsonElement read = await ReadConversationAsync(await w.AhmedAsync(), id);
        Assert.False(read.GetProperty("canHideMessages").GetBoolean());
        Assert.True(read.GetProperty("canReadAudit").GetBoolean());
        Assert.False(read.TryGetProperty("presence", out _));
        Assert.All(Messages(read), m => Assert.False(m.TryGetProperty("readBy", out _)));
    }

    [Fact]
    public async Task TheOrganizationAdministrator_FollowsLive_WithoutPresenceTypingOrReading()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid answer = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        LiveClient ahmed = await ConnectAsync(await w.AhmedAsync());

        await ConnectAsync(await w.KhaledAsync());
        await ReadUpToAsync(await w.KhaledAsync(), id, answer);
        await TypeAsync(await w.KhaledAsync(), id);
        await TypeAsync(await w.HudaAsync(), id);
        Guid message = Id(await WriteAsync(await w.KhaledAsync(), id, "سؤال"));

        // The first thing they hear.
        Assert.Equal(message, (await ahmed.NextAsync("messagePosted")).Guid("messageId"));
        Assert.Equal(id, (await ahmed.NextAsync("statusChanged")).Guid("conversationId"));
    }

    [Fact]
    public async Task TheOrganizationAdministrator_SeesWhatIsOverdue_AndNeitherClosesItNorReadsTheResponseTime()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        w.MoveTo(DayOfWeek.Wednesday, 11);
        HttpClient ahmed = await w.AhmedAsync();

        Assert.True(Assert.Single(await BranchInboxAsync(ahmed, Riyadh)).GetProperty("isOverdue").GetBoolean());

        Assert.False((await ReadConversationAsync(ahmed, id)).TryGetProperty("canClose", out _));
        await CloseAsync(ahmed, id, HttpStatusCode.Forbidden);
        await ReadResponseTimeAsync(ahmed, HttpStatusCode.Forbidden);
        await SetResponseTimeAsync(ahmed, 5, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AnOrganizationAdministratorWhoIsAlsoASupervisorOfTheBranch_Writes()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid salma = await w.AddStaffAsync("salma", OrganizationAdministrator);
        await WriteAsync(await w.StaffAsync("salma"), id, "رد", HttpStatusCode.Forbidden);

        await AssignAsync(await w.AhmedAsync(), salma, await Factory.RoleIdAsync(ConversationWorld.Supervisor), Riyadh);

        await WriteAsync(await w.StaffAsync("salma"), id, "رد سلمى");
        Assert.Equal("Supervisor", Text(Messages(await ReadConversationAsync(await w.KhaledAsync(), id))[1], "authorRole"));
    }

    [Fact]
    public async Task AnOrganizationAdministratorWhoLosesTheRole_ReadsNoMore()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid salma = await w.AddStaffAsync("salma", OrganizationAdministrator);
        HttpClient client = await w.StaffAsync("salma");
        // Keeps her signed in without the role.
        await AssignAsync(await w.AhmedAsync(), salma, await Factory.RoleIdAsync(ConversationWorld.Supervisor), Jeddah);
        await ReadConversationAsync(client, id);

        Guid role = await Factory.ScalarAsync<Guid>(
            "select \"Id\" from identity.user_role_assignments where \"UserId\" = @user and \"ScopeId\" is null", ("user", salma));
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Delete, $"/api/v1/identity/users/{salma}/access/{role}", null, HttpStatusCode.NoContent);

        await ReadConversationAsync(client, id, HttpStatusCode.NotFound);
        await AuditAsync(client, id, HttpStatusCode.NotFound);
    }
}
