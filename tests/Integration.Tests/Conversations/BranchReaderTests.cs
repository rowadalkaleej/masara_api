using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>A Branch Manager and an Academic Coordinator read the conversations of their own branch, without the audit, and
/// do nothing in them. What the outsiders of another branch are refused is in the tests of each action.</summary>
public sealed class BranchReaderTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Fact]
    public async Task BranchReaders_ReadTheirOwnBranch_WithTheFiles_AndNoOther()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid riyadhs = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid jeddahs = Id(await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync()));

        foreach ((HttpClient reader, Guid branch, Guid own, Guid otherBranch, Guid other) in new[]
        {
            (await w.SaraAsync(), Riyadh, riyadhs, Jeddah, jeddahs), (await w.NoraAsync(), Riyadh, riyadhs, Jeddah, jeddahs),
            (await w.ManalAsync(), Jeddah, jeddahs, Riyadh, riyadhs), (await w.YaraAsync(), Jeddah, jeddahs, Riyadh, riyadhs),
        })
        {
            JsonElement message = await WriteWithFilesAsync(khaled, own, "نص", [TestFile.Pdf()]);

            JsonElement listed = Assert.Single(await BranchInboxAsync(reader, branch));
            Assert.Equal(own, Id(listed));
            Assert.False(listed.TryGetProperty("isOverdue", out _));
            Assert.Equal("نص", Text(await ReadMessageAsync(reader, own, Id(message)), "text"));
            Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(reader, own, Id(Attachments(message)[0]))).StatusCode);

            await InboxRefusedAsync(reader, otherBranch);
            await ReadConversationAsync(reader, other, HttpStatusCode.NotFound);
            await AuditAsync(reader, other, HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task BranchReaders_ChangeNothing_ReadNoAudit_AndLeaveNoTrace()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        Guid khaleds = Id(Messages(question)[0]);
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");
        string before = (await ReadConversationAsync(await w.HudaAsync(), id)).GetRawText();

        foreach (HttpClient reader in new[] { await w.SaraAsync(), await w.NoraAsync() })
        {
            JsonElement read = await ReadConversationAsync(reader, id);
            Assert.All(["canWrite", "canHideMessages", "canReadAudit"], can => Assert.False(read.GetProperty(can).GetBoolean()));
            Assert.False(read.TryGetProperty("canClose", out _));
            Assert.False(read.TryGetProperty("presence", out _));
            Assert.All(Messages(read), m => Assert.False(m.TryGetProperty("readBy", out _)));

            await OpenQuestionAsync(reader, w.Student, expected: HttpStatusCode.Forbidden);
            foreach (JsonElement refused in new[]
            {
                await WriteAsync(reader, id, "رد", HttpStatusCode.Forbidden),
                await WriteWithFilesAsync(reader, id, "رد", [TestFile.Pdf()], HttpStatusCode.Forbidden),
                await EditAsync(reader, id, khaleds, "تغيير", HttpStatusCode.Forbidden),
                await DeleteAsync(reader, id, khaleds, HttpStatusCode.Forbidden),
            })
            {
                Assert.Equal("conversations.conversations.read_only", Text(refused, "code"));
            }

            Assert.Equal("conversations.messages.hiding_not_allowed", Text(await HideAsync(reader, id, khaleds, HttpStatusCode.Forbidden), "code"));
            Assert.Equal("conversations.audit.not_allowed", Text(await AuditAsync(reader, id, HttpStatusCode.Forbidden), "code"));
            await TypeAsync(reader, id, HttpStatusCode.Forbidden);
            await ReadUpToAsync(reader, id, khaleds);
        }

        Assert.Equal(before, (await ReadConversationAsync(await w.HudaAsync(), id)).GetRawText());
        Assert.Empty((await AuditAsync(await w.HudaAsync(), id)).EnumerateArray());
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from conversations.read_marks"));
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.SaraAsync()));
        Assert.Empty(await ToldAsync(await w.NoraAsync()));
    }

    [Fact]
    public async Task BranchReaders_FollowTheirBranchLive_WithoutPresenceTypingOrReading()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid answer = Id(await WriteAsync(await w.HudaAsync(), id, "رد"));
        LiveClient[] readers = [await ConnectAsync(await w.SaraAsync()), await ConnectAsync(await w.NoraAsync())];

        await ConnectAsync(await w.KhaledAsync());
        await ReadUpToAsync(await w.KhaledAsync(), id, answer);
        await TypeAsync(await w.KhaledAsync(), id);
        await TypeAsync(await w.HudaAsync(), id);
        Guid message = Id(await WriteAsync(await w.KhaledAsync(), id, "سؤال"));

        // The first thing they hear.
        foreach (LiveClient reader in readers)
        {
            Assert.Equal(message, (await reader.NextAsync("messagePosted")).Guid("messageId"));
        }
    }

    [Fact]
    public async Task WhenTheStudentChangesBranch_TheReadersOfTheNewBranchRead_AndThoseOfTheOldNoMore()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await ReadConversationAsync(await w.SaraAsync(), id);

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);

        foreach (HttpClient old in new[] { await w.SaraAsync(), await w.NoraAsync() })
        {
            await ReadConversationAsync(old, id, HttpStatusCode.NotFound);
            Assert.Empty(await BranchInboxAsync(old, Riyadh));
        }

        foreach (HttpClient now in new[] { await w.ManalAsync(), await w.YaraAsync() })
        {
            await ReadConversationAsync(now, id);
            Assert.Equal([id], (await BranchInboxAsync(now, Jeddah)).Select(Id));
        }
    }

    [Fact]
    public async Task ADeactivatedBranch_IsOutOfReachOfItsReaders_AsOfItsSupervisors()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        // Works in Jeddah, so that the request itself is let through.
        await w.AddStaffAsync("salma", ConversationWorld.BranchManager, Jeddah, Riyadh);
        HttpClient salma = await w.StaffAsync("salma");
        await ReadConversationAsync(salma, id);

        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);

        await ReadConversationAsync(salma, id, HttpStatusCode.NotFound);
        await InboxRefusedAsync(salma, Riyadh);
    }

    [Fact]
    public async Task ABranchReaderWithAnotherRole_TakesPartAsTheOneWhoMayDoMore()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        // Also a Supervisor of the branch: writes.
        Guid salma = await w.AddStaffAsync("salma", ConversationWorld.AcademicCoordinator, Riyadh);
        await WriteAsync(await w.StaffAsync("salma"), id, "رد", HttpStatusCode.Forbidden);
        await AssignAsync(await w.AhmedAsync(), salma, await Factory.RoleIdAsync(ConversationWorld.Supervisor), Riyadh);
        await WriteAsync(await w.StaffAsync("salma"), id, "رد سلمى");
        Assert.Equal("Supervisor", Text(Messages(await ReadConversationAsync(await w.KhaledAsync(), id))[1], "authorRole"));

        // Also an Organization Administrator: reads the audit.
        Guid amal = await w.AddStaffAsync("amal", "company_admin");
        await AssignAsync(await w.AhmedAsync(), amal, await Factory.RoleIdAsync(ConversationWorld.BranchManager), Riyadh);
        await AuditAsync(await w.StaffAsync("amal"), id);
    }

    [Fact]
    public async Task ABranchReaderWhoLosesTheRole_ReadsNoMore()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid salma = await w.AddStaffAsync("salma", ConversationWorld.BranchManager, Jeddah, Riyadh);
        HttpClient client = await w.StaffAsync("salma");
        await ReadConversationAsync(client, id);

        Guid role = await Factory.ScalarAsync<Guid>(
            "select \"Id\" from identity.user_role_assignments where \"UserId\" = @user and \"ScopeId\" = @branch", ("user", salma), ("branch", Riyadh));
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Delete, $"/api/v1/identity/users/{salma}/access/{role}", null, HttpStatusCode.NoContent);

        await ReadConversationAsync(client, id, HttpStatusCode.NotFound);
    }
}
