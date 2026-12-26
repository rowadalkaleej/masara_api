using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Integration.Tests.Conversations;

/// <summary>The Head Supervisor moves a conversation to the student it is about, when it was opened on another one.</summary>
public sealed class MovedConversationTests(ApiFactory factory) : LiveTestBase(factory)
{
    private const string NotAllowed = "conversations.history.student_not_allowed";

    [Fact]
    public async Task TheHeadSupervisor_MovesAConversation_WithAReason_AndItBelongsToTheOtherStudent()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, message: "سؤال خالد"));
        await WriteAsync(await w.HindAsync(), id, "إضافة هند");
        await WriteAsync(await w.HudaAsync(), id, "رد هدى");

        JsonElement candidate = Assert.Single((await MoveCandidatesAsync(layla, id)).EnumerateArray());
        Assert.Equal(["id", "fullNameAr", "fullNameEn"], Properties(candidate));
        Assert.Equal(nephew, Id(candidate));
        foreach (string? none in new[] { null, "  ", new string('س', 501) })
        {
            Assert.Contains("\"reason\"", (await MoveAsync(layla, id, nephew, none, HttpStatusCode.BadRequest)).GetRawText(), StringComparison.Ordinal);
        }

        await MoveAsync(layla, id, nephew, " عن ابن أخيه ");

        // The other branch has it, with everything in it.
        Assert.Equal([id], (await BranchInboxAsync(await w.ReemAsync(), Jeddah)).Select(Id));
        JsonElement moved = await ReadConversationAsync(await w.ReemAsync(), id);
        Assert.Equal((nephew, Jeddah), (Id(moved.GetProperty("student")), moved.GetProperty("branchId").GetGuid()));
        Assert.Equal(["سؤال خالد", "إضافة هند", "رد هدى"], Messages(moved).Select(m => Text(m, "text")));
        Assert.Equal("WaitingForGuardian", Text(moved, "status"));
        Assert.Equal([id], (await MyConversationsAsync(await w.KhaledAsync())).Select(Id));
        await WriteAsync(await w.KhaledAsync(), id, "شكرا");
        await WriteAsync(await w.ReemAsync(), id, "رد ريم");

        // Those of the student it was opened on have it no more.
        Assert.Empty(await BranchInboxAsync(await w.HudaAsync(), Riyadh));
        Assert.Empty(await MyConversationsAsync(await w.HindAsync()));
        foreach (HttpClient client in new[] { await w.HudaAsync(), await w.HindAsync(), await w.SaraAsync(), await w.NoraAsync() })
        {
            await ReadConversationAsync(client, id, HttpStatusCode.NotFound);
            await WriteAsync(client, id, "رد", HttpStatusCode.NotFound);
        }

        JsonElement entry = Assert.Single((await AuditAsync(layla, id)).EnumerateArray());
        Assert.Equal(("ConversationMoved", "عن ابن أخيه", ""), (Text(entry, "action"), Text(entry, "reason"), Text(entry, "oldText")));
        Assert.Equal((w.Student, nephew), (Id(entry.GetProperty("fromStudent")), Id(entry.GetProperty("toStudent"))));
        Assert.Equal(await Factory.UserIdAsync("layla@masara.test"), entry.GetProperty("by").GetProperty("userId").GetGuid());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("messageId").ValueKind);
        // It can go back, which is another entry.
        Assert.Equal([w.Student], (await MoveCandidatesAsync(layla, id)).EnumerateArray().Select(Id));
        await MoveAsync(layla, id, w.Student);
        Assert.Equal(2, (await AuditAsync(layla, id)).GetArrayLength());
    }

    [Fact]
    public async Task ItMovesOnlyToAnotherStudent_WhomItsOpenerHasAccessToNow()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        // Hind has access to this one, and the father who opened it has not.
        await FamilyTests.AddGuardianAsync(ahmed, w.OtherStudent, new { userId = w.HindId, link = new { relation = "Aunt", hasAccess = true } });
        await FamilyTests.AddGuardianAsync(ahmed, w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Father", hasAccess = false } });
        await FamilyTests.AddGuardianAsync(ahmed, nephew, new { userId = w.HindId, link = new { relation = "Aunt", hasAccess = true } });
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        foreach (Guid student in new[] { w.OtherStudent, w.Student, Guid.NewGuid() })
        {
            Assert.Equal(NotAllowed, Text(await MoveAsync(layla, id, student, expected: HttpStatusCode.Conflict), "code"));
        }

        await MoveAsync(layla, id, Guid.Empty, expected: HttpStatusCode.BadRequest);
        await SetLinkAsync(ahmed, nephew, w.HindId, new { relation = "Aunt", hasAccess = true, isPrimary = true });
        await SetLinkAsync(ahmed, nephew, w.KhaledId, new { relation = "Father", hasAccess = false });
        Assert.Empty((await MoveCandidatesAsync(layla, id)).EnumerateArray());
        Assert.Equal(NotAllowed, Text(await MoveAsync(layla, id, nephew, expected: HttpStatusCode.Conflict), "code"));

        Assert.Equal(w.Student, Id((await ReadConversationAsync(layla, id)).GetProperty("student")));
        Assert.Empty((await AuditAsync(layla, id)).EnumerateArray());
    }

    [Fact]
    public async Task AMove_TakesTheCareTeamMembersOut_AlsoOneWhoIsOnTheOtherCareTeamToo()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        await w.JoinCareTeamAsync(w.OtherStudent, w.CareTeamMemberId);
        HttpClient member = await w.CareTeamMemberAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await WriteAsync(member, id, "رد المعلمة");
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        await MoveAsync(layla, id, w.OtherStudent);

        await ReadConversationAsync(member, id, HttpStatusCode.NotFound);
        Assert.Empty(await AddedToAsync(member));
        JsonElement read = await ReadConversationAsync(await w.MaryamAsync(), id);
        Assert.Contains(Messages(read), m => Text(m, "text") == "رد المعلمة");
        JsonElement[] lines = [.. read.GetProperty("lines").EnumerateArray()];
        Assert.Equal(["MemberAdded", "MemberRemoved"], lines.Select(l => Text(l, "kind")));
        Assert.Equal(await Factory.UserIdAsync("layla@masara.test"), lines[1].GetProperty("by").GetProperty("userId").GetGuid());
        Assert.Empty((await ReadConversationAsync(await w.HudaAsync(), id)).GetProperty("members").EnumerateArray());
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await ReadConversationAsync(member, id);
    }

    [Fact]
    public async Task WhatWasOnItsWay_WhenItWasMoved_GoesToThoseOfTheOtherStudent()
    {
        using ConversationWorld w = await WorldAsync();
        Guid nephew = await NephewOfMaryamTooAsync(w);
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        await WriteAsync(await w.HudaAsync(), id, "رد");

        await MoveAsync(await w.LaylaAsync(), id, nephew);
        await Factory.ProcessOutboxAsync();

        // The question and the answer.
        Assert.Equal([$"/conversations/{id}"], (await ToldAsync(await w.ReemAsync())).Where(n => n.GetProperty("studentId").GetGuid() == nephew).Select(n => Text(n, "link")));
        Assert.Single(await ToldAsync(await w.KhaledAsync()));
        Assert.Single(await ToldAsync(await w.MaryamAsync()));
        foreach (HttpClient client in new[] { await w.HindAsync(), await w.HudaAsync(), await w.OmarAsync(), await w.CareTeamMemberAsync() })
        {
            Assert.Empty(await ToldAsync(client));
            Assert.Empty(await ToldAsync(client, "conversations.member_added"));
        }

        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains(id.ToString(), StringComparison.Ordinal)
            && l.Contains($"******{ConversationWorld.HindPhoneEnd} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheOverdueMark_AndTheReminder_FollowToTheOtherBranch()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        w.MoveTo(DayOfWeek.Tuesday, 11);
        await RunInboxJobAsync();

        await MoveAsync(await w.LaylaAsync(), id, nephew);
        await Factory.ProcessOutboxAsync();

        Assert.True(Flag(Assert.Single(await BranchInboxAsync(await w.ReemAsync(), Jeddah)), "isOverdue"));
        Assert.Single(await ToldAsync(await w.ReemAsync(), "conversations.overdue"));
        Assert.Empty(await ToldAsync(await w.HudaAsync(), "conversations.overdue"));
        await RunInboxJobAsync();
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(await w.ReemAsync(), "conversations.overdue"));
    }

    [Fact]
    public async Task MovedToAStudentWhoLeftTheSchool_ItIsClosed()
    {
        using ConversationWorld w = await WorldAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await SetStatusAsync(w, nephew, "Withdrawn");
        await Factory.ProcessOutboxAsync();
        Assert.Equal([nephew], (await MoveCandidatesAsync(await w.LaylaAsync(), id)).EnumerateArray().Select(Id));

        await MoveAsync(await w.LaylaAsync(), id, nephew);

        JsonElement read = await ReadConversationAsync(await w.KhaledAsync(), id);
        Assert.Equal(("Closed", false), (Text(read, "status"), Flag(read, "canWrite")));

        // Back with the first student it stays closed, until a guardian writes.
        await MoveAsync(await w.LaylaAsync(), id, w.Student);
        Assert.Equal("Closed", Text(await ReadConversationAsync(await w.KhaledAsync(), id), "status"));
        await WriteAsync(await w.KhaledAsync(), id, "سؤال");
        Assert.Equal("WaitingForSupervisor", Text(await ReadConversationAsync(await w.KhaledAsync(), id), "status"));
    }

    [Fact]
    public async Task AMove_IsToldLive_ToThoseWhoHadIt_AndAsANewConversationToThoseWhoGetIt()
    {
        using ConversationWorld w = await WorldAsync();
        Guid nephew = await NephewOfMaryamTooAsync(w);
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        Guid id = Id(question);
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        LiveClient[] had =
        [
            await ConnectAsync(await w.HudaAsync()), await ConnectAsync(await w.LaylaAsync()), await ConnectAsync(await w.CareTeamMemberAsync()),
            await ConnectAsync(await w.SaraAsync()), await ConnectAsync(await w.AhmedAsync()),
            await ConnectAsync(await w.HindAsync()), await ConnectAsync(await w.KhaledAsync()),
        ];
        LiveClient reems = await ConnectAsync(await w.ReemAsync());
        LiveClient maryams = await ConnectAsync(await w.MaryamAsync());

        await MoveAsync(await w.LaylaAsync(), id, nephew);
        await WriteAsync(await w.ReemAsync(), id, "رد ريم");

        foreach (LiveClient live in had)
        {
            Assert.Equal(id, (await live.SkipToAsync("conversationGone")).Guid("conversationId"));
        }

        foreach (LiveClient live in new[] { reems, maryams })
        {
            LiveItem opened = await live.SkipToAsync("conversationOpened");
            Assert.Equal((id, Id(Messages(question)[0]), "WaitingForSupervisor"), (opened.Guid("conversationId"), opened.Guid("messageId"), Text(opened.Data, "status")));
            await live.NextAsync("messagePosted");
        }

        // Whoever still has it hears what follows, and the others do not.
        await had[^1].NextAsync("messagePosted");
        Guid next = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        foreach (LiveClient live in new[] { had[0], had[5] })
        {
            Assert.Equal(next, (await live.NextAsync("conversationOpened")).Guid("conversationId"));
        }
    }

    [Fact]
    public async Task AChangeUnderWay_WhenItIsMoved_IsRefusedToThoseWhoLoseIt()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        StudentsTrouble trouble = new();
        await using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        using HttpClient hind = On(host, await w.HindAsync());

        // The first question after who they are is answered, and the conversation is moved before anything is changed.
        foreach (Func<Guid, Guid, Task> change in new Func<Guid, Guid, Task>[]
        {
            (id, _) => WriteAsync(hind, id, "سؤال", HttpStatusCode.NotFound),
            (id, message) => EditAsync(hind, id, message, "نص جديد", HttpStatusCode.NotFound),
            (id, message) => DeleteAsync(hind, id, message, HttpStatusCode.NotFound),
            (id, message) => ReadUpToAsync(hind, id, message, HttpStatusCode.NotFound),
        })
        {
            Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
            Guid message = Id(await WriteAsync(await w.HindAsync(), id, "نص"));
            int asked = 0;
            trouble.WhenAskedAbout = _ => Interlocked.Increment(ref asked) == 1 ? MoveAsync(layla, id, nephew) : Task.CompletedTask;

            await change(id, message);

            Assert.True(asked > 0);
            Assert.Equal(["كيف نساعده في المنزل؟", "نص"], Messages(await ReadConversationAsync(layla, id)).Select(m => Text(m, "text")));
            Assert.Single((await AuditAsync(layla, id)).EnumerateArray());
        }
    }

    [Fact]
    public async Task AMessageThatWaitsForTheMove_IsRefusedToThoseWhoLoseIt()
    {
        using ConversationWorld w = await WorldAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        HttpClient hind = await w.HindAsync();

        HttpResponseMessage written = await Factory.SendWhileAnotherCommitsAsync(
            "update conversations.conversations set \"StudentId\" = @to where \"Id\" = @id", [("to", nephew), ("id", id)],
            () => hind.PostAsJsonAsync(TestApi.Url($"{Conversations}/{id}/messages"), new { text = "سؤال" }));

        Assert.Equal(HttpStatusCode.NotFound, written.StatusCode);
        Assert.Single(Messages(await ReadConversationAsync(await w.LaylaAsync(), id)));
    }

    [Fact]
    public async Task WhoeverReadsItWhileItIsMoved_IsToldNothingOfTheOtherStudent()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        int asked = 0;
        StudentsTrouble trouble = new()
        {
            WhenAskedAbout = _ => Interlocked.Increment(ref asked) == 1 ? MoveAsync(layla, id, nephew) : Task.CompletedTask,
        };
        await using WebApplicationFactory<Program> host = HostWithStudents(trouble);
        using HttpClient hind = On(host, await w.HindAsync());

        // Found to have it, by the student it was about a moment before.
        JsonElement read = await ReadConversationAsync(hind, id);

        Assert.True(asked > 0);
        Assert.Equal((w.Student, Riyadh), (Id(read.GetProperty("student")), read.GetProperty("branchId").GetGuid()));
        Assert.Equal(nephew, Id((await ReadConversationAsync(layla, id)).GetProperty("student")));
        await ReadConversationAsync(hind, id, HttpStatusCode.NotFound);
    }

    /// <summary>Khaled's nephew in Jeddah, whom Maryam has access to as well.</summary>
    private async Task<Guid> NephewOfMaryamTooAsync(ConversationWorld w)
    {
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), nephew,
            new { userId = await Factory.UserIdAsync("maryam@parents.test"), link = new { relation = "Aunt", hasAccess = true } });
        return nephew;
    }
}
