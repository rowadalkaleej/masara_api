using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Integration.Tests.Conversations;

/// <summary>A Supervisor adds members of the student's care team to one conversation, lets them read or also write, and removes
/// them. Who of them is told about a message is in <see cref="ConversationNotificationTests"/>.</summary>
public sealed class CareTeamMemberTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string Read = "Read";
    private const string ReadAndWrite = "ReadAndWrite";

    [Fact]
    public async Task ASupervisorAndTheHeadSupervisor_AddCareTeamMembers_AndEveryoneSeesTheLines()
    {
        using ConversationWorld w = await WorldAsync();
        (HttpClient huda, HttpClient layla) = (await w.HudaAsync(), await w.LaylaAsync());
        Guid member = w.CareTeamMemberId;
        Guid lina = await w.AddStaffAsync("lina", "specialist", Riyadh);
        await w.JoinCareTeamAsync(w.Student, member);
        await w.JoinCareTeamAsync(w.Student, lina);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        Assert.Equal(["care-team-member", "lina"], (await CandidatesAsync(huda, id)).EnumerateArray().Select(p => Text(p, "fullName")));
        JsonElement before = await ReadConversationAsync(huda, id);
        Assert.True(before.GetProperty("canManageMembers").GetBoolean());
        Assert.Empty(before.GetProperty("members").EnumerateArray());
        Assert.Empty(before.GetProperty("lines").EnumerateArray());

        JsonElement added = await AddMemberAsync(huda, id, member, Read);
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await AddMemberAsync(layla, id, lina);

        Assert.Equal(["user", "permission", "addedBy", "addedAt", "hasAccess"], Properties(added));
        Assert.True(Flag(added, "hasAccess"));
        Assert.Equal((member, Read, w.HudaId), (UserOf(added, "user"), Text(added, "permission"), UserOf(added, "addedBy")));
        Assert.Empty((await CandidatesAsync(huda, id)).EnumerateArray());
        JsonElement[] members = [.. (await ReadConversationAsync(layla, id)).GetProperty("members").EnumerateArray()];
        Assert.Equal([(member, Read), (lina, ReadAndWrite)], members.Select(m => (UserOf(m, "user"), Text(m, "permission")!)));

        // The guardian sees who was added and by whom, and does not manage them.
        JsonElement khaleds = await ReadConversationAsync(await w.KhaledAsync(), id);
        Assert.False(khaleds.GetProperty("canManageMembers").GetBoolean());
        Assert.Equal(JsonValueKind.Null, khaleds.GetProperty("members").ValueKind);
        JsonElement[] lines = Lines(khaleds);
        Assert.Equal(["id", "kind", "person", "by", "at"], Properties(lines[0]));
        Assert.Equal([("MemberAdded", member), ("MemberAdded", lina)], lines.Select(l => (Text(l, "kind")!, UserOf(l, "person"))));
        Assert.Equal(w.HudaId, UserOf(lines[0], "by"));

        // Each of the others who read gets the same lines.
        foreach (HttpClient reader in new[] { huda, layla, await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.AhmedAsync() })
        {
            Assert.Equal(khaleds.GetProperty("lines").GetRawText(), (await ReadConversationAsync(reader, id)).GetProperty("lines").GetRawText());
        }
    }

    [Fact]
    public async Task OnlyAMemberOfTheCareTeam_IsAdded_Once_AndWithAPermission()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach (Guid outsider in new[] { w.CareTeamMemberId, w.OmarId, w.KhaledId, Guid.NewGuid() })
        {
            Assert.Equal("conversations.members.not_on_care_team", Text(await AddMemberAsync(huda, id, outsider, expected: HttpStatusCode.Conflict), "code"));
        }

        // On the care team of another student only.
        await w.JoinCareTeamAsync(w.OtherStudent, w.CareTeamMemberId);
        await AddMemberAsync(huda, id, w.CareTeamMemberId, expected: HttpStatusCode.Conflict);

        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        foreach (string? permission in new[] { null, "", "Write", "2", "read", "Read, ReadAndWrite" })
        {
            await AddMemberAsync(huda, id, w.CareTeamMemberId, permission, HttpStatusCode.BadRequest);
        }

        Assert.Equal("conversations.members.not_found",
            Text(await SetPermissionAsync(huda, id, w.CareTeamMemberId, Read, HttpStatusCode.NotFound), "code"));
        Assert.Equal("conversations.members.not_found", Text(await RemoveMemberAsync(huda, id, w.CareTeamMemberId, HttpStatusCode.NotFound), "code"));

        await AddMemberAsync(huda, id, w.CareTeamMemberId, Read);
        Assert.Equal("conversations.members.already_added", Text(await AddMemberAsync(huda, id, w.CareTeamMemberId, expected: HttpStatusCode.Conflict), "code"));
        await SetPermissionAsync(huda, id, w.CareTeamMemberId, "2", HttpStatusCode.BadRequest);
        Assert.Single(Lines(await ReadConversationAsync(huda, id)));
    }

    [Fact]
    public async Task TwoSupervisorsWhoAddTheSamePersonAtTheSameTime_AddThemOnce()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        HttpClient[] supervisors = [await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync(), await w.HessaAsync()];

        HttpResponseMessage[] answers = await Task.WhenAll(supervisors.Select(s => s.PostAsync(TestApi.Url($"{Conversations}/{id}/members"),
            new StringContent(JsonSerializer.Serialize(new { userId = w.CareTeamMemberId, permission = Read }), System.Text.Encoding.UTF8, "application/json"))));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        JsonElement read = await ReadConversationAsync(await w.HudaAsync(), id);
        Assert.Single(read.GetProperty("members").EnumerateArray());
        Assert.Single(Lines(read));
    }

    [Fact]
    public async Task NobodyButASupervisorOfTheBranch_ManagesTheMembers()
    {
        using ConversationWorld w = await WorldAsync();
        Guid lina = await w.AddStaffAsync("lina", "specialist", Riyadh);
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await w.JoinCareTeamAsync(w.Student, lina);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        string before = (await ReadConversationAsync(await w.HudaAsync(), id)).GetRawText();

        (HttpClient[] Refused, HttpStatusCode Status, string Code)[] everyoneElse =
        [
            ([await w.KhaledAsync(), await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.AhmedAsync()],
                HttpStatusCode.Forbidden, "conversations.members.not_allowed"),
            ([await w.ReemAsync(), await w.MaryamAsync(), await w.ManalAsync(), await w.PlatformAdministratorAsync(), await w.StaffAsync("lina")],
                HttpStatusCode.NotFound, "conversations.conversations.not_found"),
        ];
        foreach ((HttpClient[] refused, HttpStatusCode status, string code) in everyoneElse)
        {
            foreach (HttpClient client in refused)
            {
                Assert.Equal(code, Text(await CandidatesAsync(client, id, status), "code"));
                Assert.Equal(code, Text(await AddMemberAsync(client, id, lina, expected: status), "code"));
                Assert.Equal(code, Text(await SetPermissionAsync(client, id, w.CareTeamMemberId, Read, status), "code"));
                Assert.Equal(code, Text(await RemoveMemberAsync(client, id, w.CareTeamMemberId, status), "code"));
            }
        }

        Assert.Equal(before, (await ReadConversationAsync(await w.HudaAsync(), id)).GetRawText());
    }

    [Fact]
    public async Task AMember_ReachesOnlyTheConversationsTheyWereAddedTo()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid own = Id(await OpenQuestionAsync(khaled, w.Student, "الأولى"));
        Guid other = Id(await OpenQuestionAsync(khaled, w.Student, "الثانية"));
        JsonElement withFile = await WriteWithFilesAsync(khaled, other, "نص", [TestFile.Pdf()]);
        JsonElement ownFile = await WriteWithFilesAsync(khaled, own, "نص", [TestFile.Pdf()]);
        HttpClient member = await w.CareTeamMemberAsync();

        // On the care team, and in no conversation: a guardian's question reaches the Supervisors only.
        Assert.Empty(await AddedToAsync(member));
        await ReadConversationAsync(member, own, HttpStatusCode.NotFound);

        await AddMemberAsync(await w.HudaAsync(), own, w.CareTeamMemberId);

        JsonElement listed = Assert.Single(await AddedToAsync(member));
        Assert.Equal(own, Id(listed));
        Assert.False(listed.TryGetProperty("isOverdue", out _));
        JsonElement read = await ReadConversationAsync(member, own);
        Assert.True(read.GetProperty("canWrite").GetBoolean());
        Assert.All(["canHideMessages", "canReadAudit", "canManageMembers"], can => Assert.False(read.GetProperty(can).GetBoolean()));
        Assert.All(["canClose", "presence"], absent => Assert.False(read.TryGetProperty(absent, out _)));
        Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(member, own, Id(Attachments(ownFile)[0]))).StatusCode);

        await ReadConversationAsync(member, other, HttpStatusCode.NotFound);
        await WriteAsync(member, other, "رد", HttpStatusCode.NotFound);
        await EditAsync(member, other, Id(withFile), "تغيير", HttpStatusCode.NotFound);
        await DeleteAsync(member, other, Id(withFile), HttpStatusCode.NotFound);
        await AuditAsync(member, other, HttpStatusCode.NotFound);
        await CloseAsync(member, other, HttpStatusCode.NotFound);
        await TypeAsync(member, other, HttpStatusCode.NotFound);
        await ReadUpToAsync(member, other, Id(withFile), HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(member, other, Id(Attachments(withFile)[0]))).StatusCode);
        await InboxRefusedAsync(member, Riyadh);

        // The list is for those who were added.
        foreach (HttpClient client in new[] { khaled, await w.HudaAsync(), await w.LaylaAsync(), await w.SaraAsync(), await w.AhmedAsync(), await w.PlatformAdministratorAsync() })
        {
            Assert.Empty(await AddedToAsync(client));
        }
    }

    [Fact]
    public async Task TheAddedList_IsPaged_TheOneWrittenInLastFirst()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        List<Guid> ids = [];
        for (int i = 0; i < 3; i++)
        {
            ids.Add(Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student)));
            await AddMemberAsync(await w.HudaAsync(), ids[i], w.CareTeamMemberId, Read);
            Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        await WriteAsync(await w.KhaledAsync(), ids[0], "إضافة");

        JsonElement first = await SchoolWorld.SendAsync(await w.CareTeamMemberAsync(), HttpMethod.Get, $"{Conversations}/added?page=1&pageSize=2", null, HttpStatusCode.OK);
        JsonElement second = await SchoolWorld.SendAsync(await w.CareTeamMemberAsync(), HttpMethod.Get, $"{Conversations}/added?page=2&pageSize=2", null, HttpStatusCode.OK);
        Assert.Equal([ids[0], ids[2]], Items(first).Select(Id));
        Assert.Equal([ids[1]], Items(second).Select(Id));
        Assert.Equal(3, first.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task AReadOnlyMember_Reads_AndWritesOnlyOnceAllowed()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId, Read);
        HttpClient member = await w.CareTeamMemberAsync();

        Assert.False((await ReadConversationAsync(member, id)).GetProperty("canWrite").GetBoolean());
        Assert.Equal("conversations.conversations.read_only", Text(await WriteAsync(member, id, "رد", HttpStatusCode.Forbidden), "code"));
        await WriteWithFilesAsync(member, id, "رد", [TestFile.Pdf()], HttpStatusCode.Forbidden);
        await TypeAsync(member, id, HttpStatusCode.Forbidden);

        Assert.Equal(ReadAndWrite, Text(await SetPermissionAsync(await w.OmarAsync(), id, w.CareTeamMemberId, ReadAndWrite), "permission"));
        Guid message = Id(await WriteAsync(member, id, "رد"));

        Assert.Equal(Read, Text(await SetPermissionAsync(await w.LaylaAsync(), id, w.CareTeamMemberId, Read), "permission"));
        await WriteAsync(member, id, "رد", HttpStatusCode.Forbidden);
        await EditAsync(member, id, message, "تغيير", HttpStatusCode.Forbidden);
        await DeleteAsync(member, id, message, HttpStatusCode.Forbidden);

        // A change of permission leaves no line.
        Assert.Single(Lines(await ReadConversationAsync(member, id)));
    }

    [Fact]
    public async Task AWritingMember_IsTheAuthor_AndChangesOnlyTheirOwnMessages()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        (Guid id, Guid khaleds) = (Id(question), Id(Messages(question)[0]));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        HttpClient member = await w.CareTeamMemberAsync();

        Guid own = Id(await WriteAsync(member, id, "نص قديم"));
        JsonElement read = await ReadMessageAsync(await w.KhaledAsync(), id, own);
        Assert.Equal("CareTeamMember", Text(read, "authorRole"));
        Assert.Equal(w.CareTeamMemberId, UserOf(read, "author"));

        await EditAsync(member, id, own, "نص جديد");
        foreach (JsonElement refused in new[]
        {
            await EditAsync(member, id, khaleds, "تغيير", HttpStatusCode.Forbidden), await DeleteAsync(member, id, khaleds, HttpStatusCode.Forbidden),
            await EditAsync(await w.HudaAsync(), id, own, "تغيير", HttpStatusCode.Forbidden),
        })
        {
            Assert.Equal("conversations.messages.not_author", Text(refused, "code"));
        }

        await EditAsync(await w.KhaledAsync(), id, khaleds, "سؤال معدل");
        Assert.Equal("conversations.messages.hiding_not_allowed", Text(await HideAsync(member, id, khaleds, HttpStatusCode.Forbidden), "code"));
        Assert.Equal("conversations.audit.not_allowed", Text(await AuditAsync(member, id, HttpStatusCode.Forbidden), "code"));
        Assert.Equal("conversations.conversations.closing_not_allowed", Text(await CloseAsync(member, id, HttpStatusCode.Forbidden), "code"));
        await OpenQuestionAsync(member, w.Student, expected: HttpStatusCode.Forbidden);

        // Only the current text of each message.
        string seen = (await ReadConversationAsync(member, id)).GetRawText();
        Assert.Equal("سؤال معدل", Text(await ReadMessageAsync(member, id, khaleds), "text"));
        Assert.DoesNotContain("كيف نساعده", JsonElement.Parse(seen).ToString(), StringComparison.Ordinal);

        await DeleteAsync(member, id, own);
        Assert.Equal("Deleted", Text(await ReadMessageAsync(await w.KhaledAsync(), id, own), "state"));
    }

    [Fact]
    public async Task AMembersMessage_ChangesNeitherTheStatus_NorTheOverdueMark()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        w.MoveTo(DayOfWeek.Wednesday, 10);
        Assert.True(Assert.Single(await BranchInboxAsync(await w.HudaAsync(), Riyadh)).GetProperty("isOverdue").GetBoolean());

        await WriteAsync(await w.CareTeamMemberAsync(), id, "رد");
        JsonElement listed = Assert.Single(await BranchInboxAsync(await w.HudaAsync(), Riyadh));
        Assert.True(listed.GetProperty("isOverdue").GetBoolean());
        Assert.Equal("WaitingForSupervisor", Text(listed, "status"));

        await WriteAsync(await w.HudaAsync(), id, "رد");
        await WriteAsync(await w.CareTeamMemberAsync(), id, "إضافة");
        Assert.Equal("WaitingForGuardian", Text(await ReadConversationAsync(await w.HudaAsync(), id), "status"));

        await CloseAsync(await w.HudaAsync(), id);
        await WriteAsync(await w.CareTeamMemberAsync(), id, "إضافة أخرى");
        Assert.Equal("Closed", Text(await ReadConversationAsync(await w.HudaAsync(), id), "status"));
    }

    [Fact]
    public async Task ARemovedMember_IsRefusedAtOnce_AndTheirMessagesStay_AlsoTheirsOnceAddedAgain()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        HttpClient member = await w.CareTeamMemberAsync();
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        Guid message = Id(await WriteAsync(member, id, "رد"));
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        await RemoveMemberAsync(await w.OmarAsync(), id, w.CareTeamMemberId);

        await ReadConversationAsync(member, id, HttpStatusCode.NotFound);
        await WriteAsync(member, id, "رد", HttpStatusCode.NotFound);
        await EditAsync(member, id, message, "تغيير", HttpStatusCode.NotFound);
        Assert.Empty(await AddedToAsync(member));
        await RemoveMemberAsync(await w.OmarAsync(), id, w.CareTeamMemberId, HttpStatusCode.NotFound);
        JsonElement read = await ReadConversationAsync(await w.HudaAsync(), id);
        Assert.Empty(read.GetProperty("members").EnumerateArray());
        Assert.Equal("CareTeamMember", Text(Messages(read)[1], "authorRole"));
        Assert.Equal("رد", Text(Messages(read)[1], "text"));
        Assert.Equal([w.CareTeamMemberId], (await CandidatesAsync(await w.HudaAsync(), id)).EnumerateArray().Select(p => p.GetProperty("userId").GetGuid()));

        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);

        await EditAsync(member, id, message, "رد معدل");
        JsonElement[] lines = Lines(await ReadConversationAsync(await w.KhaledAsync(), id));
        Assert.Equal([("MemberAdded", w.HudaId), ("MemberRemoved", w.OmarId), ("MemberAdded", w.HudaId)], lines.Select(l => (Text(l, "kind")!, UserOf(l, "by"))));
        Assert.Equal(3, lines.Select(l => Text(l, "id")).Distinct().Count());
        Assert.True(lines[0].GetProperty("at").GetDateTimeOffset() < lines[1].GetProperty("at").GetDateTimeOffset());
        await DeleteAsync(member, id, message);
    }

    [Theory]
    [InlineData("care team")]
    [InlineData("role")]
    [InlineData("branch")]
    public async Task AMemberWhoLeavesTheCareTeam_OrTheBranch_IsRefusedAtOnce(string leaves)
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        // Signed in to work in Jeddah, so that the request itself is let through.
        Guid lina = await w.AddStaffAsync("lina", ConversationWorld.AcademicCoordinator, Jeddah);
        await AssignAsync(ahmed, lina, await Factory.RoleIdAsync("teacher"), Riyadh);
        await w.JoinCareTeamAsync(w.Student, lina);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, lina);
        HttpClient member = await w.StaffAsync("lina");
        Guid message = Id(await WriteAsync(member, id, "رد"));

        HttpClient supervisor = await w.HudaAsync();
        if (leaves == "care team")
        {
            await w.LeaveCareTeamAsync(w.Student, lina);
        }
        else if (leaves == "role")
        {
            Guid role = await Factory.ScalarAsync<Guid>(
                "select \"Id\" from identity.user_role_assignments where \"UserId\" = @user and \"ScopeId\" = @branch", ("user", lina), ("branch", Riyadh));
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"/api/v1/identity/users/{lina}/access/{role}", null, HttpStatusCode.NoContent);
        }
        else
        {
            SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.OtherStudent}/enrolments",
                new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/enrolments",
                new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
                new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);
            supervisor = await w.ReemAsync();
        }

        // As the Academic Coordinator of Jeddah they read what moved there, as anyone with that role, and write no more.
        await WriteAsync(member, id, "رد", leaves == "branch" ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound);
        await ReadConversationAsync(member, id, leaves == "branch" ? HttpStatusCode.OK : HttpStatusCode.NotFound);
        Assert.Empty(await AddedToAsync(member));
        JsonElement read = await ReadConversationAsync(supervisor, id);
        JsonElement listed = Assert.Single(read.GetProperty("members").EnumerateArray());
        Assert.Equal((lina, false), (UserOf(listed, "user"), Flag(listed, "hasAccess")));
        Assert.Empty((await CandidatesAsync(supervisor, id)).EnumerateArray());
        Assert.Contains(Messages(read), m => Id(m) == message);

        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(member));
        Assert.Empty(await ToldAsync(member, "conversations.member_added"));

        if (leaves == "care team")
        {
            // Nothing is left to manage: with the care team the membership ended.
            Assert.Empty((await ReadConversationAsync(supervisor, id)).GetProperty("members").EnumerateArray());
            await RemoveMemberAsync(supervisor, id, lina, HttpStatusCode.NotFound);
            return;
        }

        // Managed as any other member.
        JsonElement changed = await SetPermissionAsync(supervisor, id, lina, Read);
        Assert.Equal((Read, false), (Text(changed, "permission"), Flag(changed, "hasAccess")));
        await RemoveMemberAsync(supervisor, id, lina);
        Assert.Empty((await ReadConversationAsync(supervisor, id)).GetProperty("members").EnumerateArray());
    }

    [Fact]
    public async Task AMemberWhoLeavesTheCareTeam_IsRemoved_AndMustBeAddedAgainOnceBack()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(huda, id, w.CareTeamMemberId);
        HttpClient member = await w.CareTeamMemberAsync();
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        await w.LeaveCareTeamAsync(w.Student, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid missed = Id(await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر"));
        await Factory.ProcessOutboxAsync();

        await ReadConversationAsync(member, id, HttpStatusCode.NotFound);
        await WriteAsync(member, id, "رد", HttpStatusCode.NotFound);
        Assert.Empty(await AddedToAsync(member));
        Assert.Empty(await ToldAsync(member));

        // Everyone sees that they were removed, the guardian too, and by whom: the one who took them off the care team.
        Guid layla = await Factory.UserIdAsync("layla@masara.test");
        foreach (HttpClient reader in new[] { huda, await w.KhaledAsync() })
        {
            Assert.Equal([("MemberAdded", w.CareTeamMemberId, w.HudaId), ("MemberRemoved", w.CareTeamMemberId, layla)],
                Lines(await ReadConversationAsync(reader, id)).Select(l => (Text(l, "kind")!, UserOf(l, "person"), UserOf(l, "by"))));
        }

        Assert.Empty((await ReadConversationAsync(huda, id)).GetProperty("members").EnumerateArray());
        Assert.Equal([w.CareTeamMemberId], (await CandidatesAsync(huda, id)).EnumerateArray().Select(p => p.GetProperty("userId").GetGuid()));

        await AddMemberAsync(huda, id, w.CareTeamMemberId, Read);
        Assert.Contains(Messages(await ReadConversationAsync(member, id)), m => Id(m) == missed);
        Assert.Equal([id], (await AddedToAsync(member)).Select(Id));
    }

    [Fact]
    public async Task LeavingTheCareTeam_EndsOnlyTheirOwnMembership_InTheConversationsAboutThatStudent()
    {
        using ConversationWorld w = await WorldAsync();
        (HttpClient huda, HttpClient khaled, HttpClient layla) = (await w.HudaAsync(), await w.KhaledAsync(), await w.LaylaAsync());
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await w.JoinCareTeamAsync(w.OtherStudent, w.CareTeamMemberId);
        Guid lina = await AddLinaAsync(w);
        Guid first = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid second = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid hidden = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid ofTheOther = Id(await OpenQuestionAsync(khaled, w.OtherStudent));
        foreach (Guid id in new[] { first, second, hidden, ofTheOther })
        {
            await AddMemberAsync(huda, id, w.CareTeamMemberId);
        }

        await AddMemberAsync(huda, first, lina);
        await HideConversationAsync(layla, hidden);

        await w.LeaveCareTeamAsync(w.Student, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();

        Assert.Equal([lina], (await ReadConversationAsync(huda, first)).GetProperty("members").EnumerateArray().Select(m => UserOf(m, "user")));
        Assert.Empty((await ReadConversationAsync(huda, second)).GetProperty("members").EnumerateArray());
        Assert.Equal([ofTheOther], (await AddedToAsync(await w.CareTeamMemberAsync())).Select(Id));
        await WriteAsync(await w.CareTeamMemberAsync(), ofTheOther, "رد");

        // A hidden conversation changes no more.
        Assert.Equal("MemberAdded", Text(Assert.Single(Lines(await ReadConversationAsync(layla, hidden))), "kind"));
    }

    [Fact]
    public async Task AMemberAddedAgain_BeforeTheirLeavingIsHandled_Stays_AndHandlingItTwiceAddsNoLine()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid again = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid old = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(huda, again, w.CareTeamMemberId);
        await AddMemberAsync(huda, old, w.CareTeamMemberId);
        HttpClient member = await w.CareTeamMemberAsync();
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        await w.LeaveCareTeamAsync(w.Student, w.CareTeamMemberId);
        await RemoveMemberAsync(huda, again, w.CareTeamMemberId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await AddMemberAsync(huda, again, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();
        await HandleLeavingAgainAsync();

        Assert.Equal([again], (await AddedToAsync(member)).Select(Id));
        await WriteAsync(member, again, "رد");
        await ReadConversationAsync(member, old, HttpStatusCode.NotFound);
        Assert.Equal(["MemberAdded", "MemberRemoved", "MemberAdded"], Lines(await ReadConversationAsync(huda, again)).Select(l => Text(l, "kind")));
        Assert.Equal(["MemberAdded", "MemberRemoved"], Lines(await ReadConversationAsync(huda, old)).Select(l => Text(l, "kind")));
    }

    [Fact]
    public async Task SomeoneBeingAdded_WhileTheirLeavingIsHandled_IsRemovedToo()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(huda, id, w.CareTeamMemberId);
        await RemoveMemberAsync(huda, id, w.CareTeamMemberId);
        await w.LeaveCareTeamAsync(w.Student, w.CareTeamMemberId);

        // Whoever adds them found them on the care team just before they left it, and is done a little later.
        await ProcessOutboxWhileAnotherCommitsAsync(
            """
            select 1 from conversations.conversations where "Id" = @id for update;
            update conversations.participants set "RemovedAt" = null, "RemovedBy" = null, "AddedAt" = @later where "ConversationId" = @id and "UserId" = @user
            """,
            ("id", id), ("later", Factory.Clock.GetUtcNow().AddSeconds(1)), ("user", w.CareTeamMemberId));

        Assert.Empty((await ReadConversationAsync(huda, id)).GetProperty("members").EnumerateArray());
    }

    [Fact]
    public async Task AConversationMovedAway_WhileTheLeavingIsHandled_KeepsTheMembersItHasThere()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await w.JoinCareTeamAsync(w.OtherStudent, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(huda, id, w.CareTeamMemberId);
        await w.LeaveCareTeamAsync(w.Student, w.CareTeamMemberId);

        await ProcessOutboxWhileAnotherCommitsAsync(
            "update conversations.conversations set \"StudentId\" = @to where \"Id\" = @id", ("to", w.OtherStudent), ("id", id));

        Assert.Equal([id], (await AddedToAsync(await w.CareTeamMemberAsync())).Select(Id));
        Assert.Single(Lines(await ReadConversationAsync(huda, id)));
    }

    [Fact]
    public async Task LeavingTheCareTeam_IsToldLive_AlsoToTheOneWhoLeft()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();
        LiveClient[] told = [await ConnectAsync(await w.CareTeamMemberAsync()), await ConnectAsync(await w.KhaledAsync()), await ConnectAsync(await w.OmarAsync())];

        await w.LeaveCareTeamAsync(w.Student, w.CareTeamMemberId);
        await Factory.ProcessOutboxAsync();

        foreach (LiveClient live in told)
        {
            Assert.Equal(id, (await live.SkipToAsync("membersChanged")).Guid("conversationId"));
        }
    }

    [Fact]
    public async Task AMemberWhoComesBackToTheBranch_HasTheirConversationsAgain_ButNotOneTheyWereRemovedFrom()
    {
        using ConversationWorld w = await WorldAsync();
        (HttpClient huda, HttpClient ahmed) = (await w.HudaAsync(), await w.AhmedAsync());
        // Signed in to work in Jeddah, so that the request itself is let through.
        Guid lina = await w.AddStaffAsync("lina", ConversationWorld.AcademicCoordinator, Jeddah);
        await AssignAsync(ahmed, lina, await Factory.RoleIdAsync("teacher"), Riyadh);
        await w.JoinCareTeamAsync(w.Student, lina);
        Guid kept = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid removed = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(huda, kept, lina);
        await AddMemberAsync(huda, removed, lina);
        HttpClient member = await w.StaffAsync("lina");

        Guid role = await Factory.ScalarAsync<Guid>(
            "select \"Id\" from identity.user_role_assignments where \"UserId\" = @user and \"ScopeId\" = @branch", ("user", lina), ("branch", Riyadh));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Delete, $"/api/v1/identity/users/{lina}/access/{role}", null, HttpStatusCode.NoContent);
        await Factory.ProcessOutboxAsync();
        await ReadConversationAsync(member, kept, HttpStatusCode.NotFound);
        await RemoveMemberAsync(huda, removed, lina);
        await AssignAsync(ahmed, lina, await Factory.RoleIdAsync("teacher"), Riyadh);

        Assert.Equal([kept], (await AddedToAsync(member)).Select(Id));
        await WriteAsync(member, kept, "رد");
        await ReadConversationAsync(member, removed, HttpStatusCode.NotFound);
        Assert.True(Flag(Assert.Single((await ReadConversationAsync(huda, kept)).GetProperty("members").EnumerateArray()), "hasAccess"));
    }

    [Fact]
    public async Task AMembersMessageThatWaitsForTheirRemoval_IsRefused()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        HttpClient member = await w.CareTeamMemberAsync();

        HttpResponseMessage written = await Factory.SendWhileAnotherCommitsAsync(
            """
            select 1 from conversations.conversations where "Id" = @id for update;
            update conversations.participants set "RemovedAt" = now(), "RemovedBy" = @by where "ConversationId" = @id and "UserId" = @user
            """,
            [("id", id), ("by", w.HudaId), ("user", w.CareTeamMemberId)],
            () => member.PostAsJsonAsync(TestApi.Url($"{Conversations}/{id}/messages"), new { text = "رد" }));

        Assert.Equal(HttpStatusCode.NotFound, written.StatusCode);
        Assert.Single(Messages(await ReadConversationAsync(await w.HudaAsync(), id)));
    }

    [Fact]
    public async Task AMemberWhoIsRemoved_WhileTheyChangeSomething_IsRefused()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        HttpClient huda = await w.HudaAsync();
        StudentsTrouble trouble = new();
        await using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        using HttpClient member = On(host, await w.CareTeamMemberAsync());

        // The first question after who they are is answered, and they are removed before anything is changed.
        foreach (Func<Guid, Guid, Task> change in new Func<Guid, Guid, Task>[]
        {
            (id, _) => WriteAsync(member, id, "إضافة", HttpStatusCode.NotFound),
            (id, message) => EditAsync(member, id, message, "نص جديد", HttpStatusCode.NotFound),
            (id, message) => DeleteAsync(member, id, message, HttpStatusCode.NotFound),
        })
        {
            Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
            await AddMemberAsync(huda, id, w.CareTeamMemberId);
            Guid message = Id(await WriteAsync(await w.CareTeamMemberAsync(), id, "رد"));
            int asked = 0;
            trouble.WhenAskedAbout = _ => Interlocked.Increment(ref asked) == 1 ? RemoveMemberAsync(huda, id, w.CareTeamMemberId) : Task.CompletedTask;

            await change(id, message);

            Assert.True(asked > 0);
            JsonElement read = await ReadConversationAsync(huda, id);
            Assert.Equal(["كيف نساعده في المنزل؟", "رد"], Messages(read).Select(m => Text(m, "text")));
            Assert.Empty((await AuditAsync(huda, id)).EnumerateArray());
        }
    }

    [Fact]
    public async Task SomeoneWithAnotherRoleToo_TakesPartAsTheOneWhoMayDoMore()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        (string Name, string Role, Guid? Branch, string Permission, string? WritesAs)[] people =
        [
            ("supervises", ConversationWorld.Supervisor, Riyadh, Read, "Supervisor"),
            ("manages", ConversationWorld.BranchManager, Riyadh, ReadAndWrite, "CareTeamMember"),
            ("administers", "company_admin", null, Read, null),
        ];
        foreach ((string name, string role, Guid? branch, string permission, string? writesAs) in people)
        {
            Guid user = await w.AddStaffAsync(name, "teacher", Riyadh);
            Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, user, await Factory.RoleIdAsync(role), branch)).StatusCode);
            await w.JoinCareTeamAsync(w.Student, user);
            await AddMemberAsync(await w.HudaAsync(), id, user, permission);
            HttpClient client = await w.StaffAsync(name);
            JsonElement written = await WriteAsync(client, id, "رد", writesAs is null ? HttpStatusCode.Forbidden : HttpStatusCode.Created);
            if (writesAs is not null)
            {
                Assert.Equal(writesAs, Text(written, "authorRole"));
            }
        }

        // Added as read-only, the Organization Administrator still reads the audit.
        await AuditAsync(await w.StaffAsync("administers"), id);

        // A guardian of the student stays a guardian.
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId, Read);
        await FamilyTests.AddGuardianAsync(ahmed, w.Student, new { userId = w.CareTeamMemberId, link = new { relation = "Aunt", hasAccess = true } });
        Assert.Equal("Guardian", Text(await WriteAsync(await w.CareTeamMemberAsync(), id, "سؤال"), "authorRole"));
    }

    [Fact]
    public async Task EveryChangeOfTheMembers_IsToldLive_ToWhoeverHasTheConversation()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        HttpClient huda = await w.HudaAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        LiveClient member = await ConnectAsync(await w.CareTeamMemberAsync());
        LiveClient outsider = await ConnectAsync(await w.ReemAsync());
        LiveClient[] readers =
        [
            await ConnectAsync(await w.HindAsync()), await ConnectAsync(await w.OmarAsync()), await ConnectAsync(await w.LaylaAsync()),
            await ConnectAsync(await w.SaraAsync()), await ConnectAsync(await w.AhmedAsync()),
        ];

        await AddMemberAsync(huda, id, w.CareTeamMemberId, Read);
        LiveItem added = await member.NextAsync("membersChanged");
        Assert.Equal(["conversationId"], Properties(added.Data));
        Assert.Equal(id, added.Guid("conversationId"));
        await SetPermissionAsync(huda, id, w.CareTeamMemberId, ReadAndWrite);
        await member.NextAsync("membersChanged");
        // The same permission again changes nothing.
        await SetPermissionAsync(huda, id, w.CareTeamMemberId, ReadAndWrite);
        await RemoveMemberAsync(huda, id, w.CareTeamMemberId);
        // Told although they take no part any more: their open page reads again, and is refused.
        Assert.Equal(["conversationId"], Properties((await member.NextAsync("membersChanged")).Data));
        await WriteAsync(await w.KhaledAsync(), id, "إضافة");

        foreach (LiveClient reader in readers)
        {
            await reader.SkipToAsync("membersChanged");
            await reader.NextAsync("membersChanged");
            await reader.NextAsync("membersChanged");
            await reader.NextAsync("messagePosted");
        }

        // Not the message, and nothing at all to the outsider: what they hear next is of the next conversation.
        Guid next = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(huda, next, w.CareTeamMemberId, Read);
        Assert.Equal(next, (await member.NextAsync("membersChanged")).Guid("conversationId"));
        Guid jeddahs = Id(await OpenQuestionAsync(await w.KhaledAsync(), await w.AddKhaledsNephewInJeddahAsync()));
        Assert.Equal(jeddahs, (await outsider.NextAsync("conversationOpened")).Guid("conversationId"));
    }

    [Fact]
    public async Task AMember_FollowsTheirConversationLive_AndNoOther_WithoutPresenceTypingOrReading()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        (HttpClient khaled, HttpClient huda) = (await w.KhaledAsync(), await w.HudaAsync());
        Guid own = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid other = Id(await OpenQuestionAsync(khaled, w.Student));
        await AddMemberAsync(huda, own, w.CareTeamMemberId);
        LiveClient member = await ConnectAsync(await w.CareTeamMemberAsync());
        LiveClient khaleds = await ConnectAsync(khaled);
        LiveClient omars = await ConnectAsync(await w.OmarAsync());

        Guid answer = Id(await WriteAsync(huda, other, "رد"));
        await ReadUpToAsync(khaled, other, answer);
        await AddMemberAsync(huda, other, await AddLinaAsync(w));
        await TypeAsync(khaled, own);
        await TypeAsync(huda, own);
        Guid message = Id(await WriteAsync(huda, own, "رد"));

        // The first things they hear.
        Assert.Equal(message, (await member.NextAsync("messagePosted")).Guid("messageId"));
        Assert.Equal(own, (await member.NextAsync("statusChanged")).Guid("conversationId"));

        // Nor is anybody told that they write, neither when they begin nor when they stop: only of the message.
        foreach (LiveClient live in new[] { khaleds, omars })
        {
            while ((await live.SkipToAsync("statusChanged")).Guid("conversationId") != own)
            {
            }
        }

        await TypeAsync(await w.CareTeamMemberAsync(), own);
        await ReadUpToAsync(await w.CareTeamMemberAsync(), own, message);
        Guid theirs = Id(await WriteAsync(await w.CareTeamMemberAsync(), own, "رد"));
        Assert.Equal(theirs, (await khaleds.NextAsync("messagePosted")).Guid("messageId"));
        Assert.Equal(theirs, (await omars.NextAsync("messagePosted")).Guid("messageId"));
        Assert.Equal(theirs, (await member.NextAsync("messagePosted")).Guid("messageId"));
        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from conversations.read_marks where \"UserId\" = @user", ("user", w.CareTeamMemberId)));
        Assert.All(Messages(await ReadConversationAsync(await w.CareTeamMemberAsync(), own)), m => Assert.False(m.TryGetProperty("readBy", out _)));
    }

    /// <summary>As when the host stopped before it could note that the event was handled.</summary>
    private async Task HandleLeavingAgainAsync()
    {
        Assert.Equal(1, await Factory.ExecuteAsync("delete from shared.inbox_messages where handler_name like '%CareTeamMemberLeft%'"));
        Assert.Equal(1, await Factory.ExecuteAsync(
            "update shared.outbox_messages set processed_utc = null, next_attempt_utc = occurred_utc where type like '%CareTeamMemberLeft%'"));
        await Factory.ProcessOutboxAsync();
    }

    private Task ProcessOutboxWhileAnotherCommitsAsync(string sql, params (string Name, object Value)[] parameters) =>
        Factory.SendWhileAnotherCommitsAsync(sql, parameters, async () =>
        {
            await Factory.ProcessOutboxAsync();
            return new HttpResponseMessage();
        });

    private static async Task<Guid> AddLinaAsync(ConversationWorld w)
    {
        Guid lina = await w.AddStaffAsync("lina", "specialist", w.Riyadh);
        await w.JoinCareTeamAsync(w.Student, lina);
        return lina;
    }

    private static JsonElement[] Lines(JsonElement conversation) => [.. conversation.GetProperty("lines").EnumerateArray()];

    private static Guid UserOf(JsonElement element, string person) => element.GetProperty(person).GetProperty("userId").GetGuid();
}
