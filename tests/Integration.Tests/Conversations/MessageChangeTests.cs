using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>A person edits and deletes their own messages, at any time, and nobody else's.</summary>
public sealed class MessageChangeTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task APerson_EditsTheirOwnMessage_LongAfter_AndReadersGetTheNewTextMarkedEdited()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid khaleds = Id(await WriteWithFilesAsync(await w.KhaledAsync(), question, "نص خالد", [TestFile.Pdf()]));
        Guid hudas = Id(await WriteAsync(await w.HudaAsync(), question, "نص هدى"));
        JsonElement before = await ReadMessageAsync(await w.HindAsync(), question, khaleds);
        Assert.Equal("Normal", Text(before, "state"));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("editedAt").ValueKind);

        w.MoveOn(TimeSpan.FromDays(400));
        DateTimeOffset now = Factory.Clock.GetUtcNow();
        JsonElement edited = await EditAsync(await w.KhaledAsync(), question, khaleds, "  نص خالد الجديد ");
        await EditAsync(await w.HudaAsync(), question, hudas, "نص هدى الجديد");

        foreach (HttpClient reader in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.HudaAsync(), await w.LaylaAsync() })
        {
            foreach ((Guid id, string text) in new[] { (khaleds, "نص خالد الجديد"), (hudas, "نص هدى الجديد") })
            {
                JsonElement read = await ReadMessageAsync(reader, question, id);
                Assert.Equal(text, Text(read, "text"));
                Assert.Equal("Edited", Text(read, "state"));
                Assert.InRange(read.GetProperty("editedAt").GetDateTimeOffset(), now.AddSeconds(-1), now.AddMinutes(1));
            }
        }

        // The rest of the message is as it was, its files included, and the edit answers with the message as it is read.
        JsonElement after = await ReadMessageAsync(await w.HindAsync(), question, khaleds);
        foreach (string unchanged in new[] { "sentAt", "author", "authorRole", "attachments" })
        {
            Assert.Equal(before.GetProperty(unchanged).GetRawText(), after.GetProperty(unchanged).GetRawText());
        }

        Assert.Equal(after.GetRawText(), edited.GetRawText());
    }

    [Fact]
    public async Task WhileTheBranchIsDeactivated_AGuardianNeitherEditsNorDeletes_UntilTheStudentIsMoved()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient reem = await w.ReemAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid message = Id(await WriteAsync(khaled, question, "نص خالد"));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();

        foreach (JsonElement refused in new[]
        {
            await EditAsync(khaled, question, message, "نص جديد", HttpStatusCode.Conflict),
            await DeleteAsync(khaled, question, message, HttpStatusCode.Conflict),
        })
        {
            Assert.Equal("conversations.questions.branch_inactive", Text(refused, "code"));
        }

        // Only who takes part learns about the branch.
        foreach (HttpClient outsider in new[] { await w.MaryamAsync(), reem, await w.PlatformAdministratorAsync() })
        {
            JsonElement edit = await EditAsync(outsider, question, message, "نص", HttpStatusCode.NotFound);
            JsonElement delete = await DeleteAsync(outsider, question, message, HttpStatusCode.NotFound);
            Assert.All([edit, delete], e => Assert.Equal("conversations.conversations.not_found", Text(e, "code")));
        }

        JsonElement read = await ReadMessageAsync(khaled, question, message);
        Assert.Equal("نص خالد", Text(read, "text"));
        Assert.Equal("Normal", Text(read, "state"));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);
        Assert.Empty((await AuditAsync(reem, question)).EnumerateArray());
        await EditAsync(khaled, question, message, "نص جديد");
        await DeleteAsync(khaled, question, message);
        Assert.Equal("Deleted", Text(await ReadMessageAsync(reem, question, message), "state"));
    }

    [Fact]
    public async Task AnEditedMessage_StillNeedsText_UnlessItHasFiles()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid plain = Id(await WriteAsync(khaled, question, "نص"));
        Guid withFile = Id(await WriteWithFilesAsync(khaled, question, "نص", [TestFile.Pdf()]));

        foreach ((string text, string code) in new[] { ("  ", "validation.required"), (new string('ع', 4001), "validation.max_length") })
        {
            JsonElement refused = await EditAsync(khaled, question, plain, text, HttpStatusCode.BadRequest);
            JsonElement error = Assert.Single(refused.GetProperty("errors").EnumerateArray());
            Assert.Equal("text", Text(error, "field"));
            Assert.Equal(code, Text(error, "code"));
        }

        Assert.Equal("Normal", Text(await ReadMessageAsync(khaled, question, plain), "state"));
        Assert.Equal(string.Empty, Text(await EditAsync(khaled, question, withFile, null), "text"));
    }

    [Fact]
    public async Task APerson_DeletesTheirOwnMessage_LongAfter_AndReadersGetALineInItsPlace()
    {
        using ConversationWorld w = await WorldAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        JsonElement khaleds = await WriteWithFilesAsync(await w.KhaledAsync(), question, "سر خالد", [TestFile.Pdf()]);
        JsonElement hudas = await WriteWithFilesAsync(await w.HudaAsync(), question, "سر هدى", [TestFile.Image()]);
        await EditAsync(await w.KhaledAsync(), question, Id(khaleds), "سر خالد المعدل");

        w.MoveOn(TimeSpan.FromDays(400));
        await DeleteAsync(await w.KhaledAsync(), question, Id(khaleds));
        await DeleteAsync(await w.HudaAsync(), question, Id(hudas));

        foreach (HttpClient reader in new[] { await w.KhaledAsync(), await w.HindAsync(), await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement conversation = await ReadConversationAsync(reader, question);
            Assert.Equal(["Normal", "Deleted", "Deleted"], Messages(conversation).Select(m => Text(m, "state")));
            Assert.All(Messages(conversation)[1..], AssertEmptyLine);
            Assert.DoesNotContain("سر", string.Concat(Messages(conversation).Select(m => Text(m, "text"))), StringComparison.Ordinal);
            foreach (JsonElement message in new[] { khaleds, hudas })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await OpenFileAsync(reader, question, Id(Attachments(message)[0]))).StatusCode);
            }
        }
    }

    [Fact]
    public async Task ADeletedMessage_IsKept_WithItsFiles()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid message = Id(await WriteWithFilesAsync(khaled, question, "نص خالد", [TestFile.Pdf()]));

        await DeleteAsync(khaled, question, message);

        await AssertStillStoredAsync(message, "نص خالد", TestFile.Pdf());
    }

    [Fact]
    public async Task TheHeadSupervisor_EditsAndDeletesAMessageOfTheirOwn()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient layla = await w.LaylaAsync();
        Guid question = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Guid message = Id(await WriteAsync(layla, question, "نص ليلى"));

        await EditAsync(layla, question, message, "نص ليلى الجديد");
        Assert.Equal("نص ليلى الجديد", Text(await ReadMessageAsync(await w.KhaledAsync(), question, message), "text"));

        await DeleteAsync(layla, question, message);
        Assert.Equal("Deleted", Text(await ReadMessageAsync(await w.KhaledAsync(), question, message), "state"));
    }

    [Fact]
    public async Task AnEditThatChangesNothing_LeavesTheMessageAsItIs_AndNoEntry()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid message = Id(await WriteAsync(khaled, question, "نص"));
        JsonElement before = await ReadMessageAsync(khaled, question, message);

        Assert.Equal(before.GetRawText(), (await EditAsync(khaled, question, message, "  نص ")).GetRawText());

        Assert.Equal(before.GetRawText(), (await ReadMessageAsync(khaled, question, message)).GetRawText());
        Assert.Empty((await AuditAsync(await w.HudaAsync(), question)).EnumerateArray());
        await EditAsync(await w.HindAsync(), question, message, "نص", HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task NobodyEditsOrDeletes_AnotherPersonsMessage()
    {
        using ConversationWorld w = await WorldAsync();
        JsonElement question = await OpenQuestionAsync(await w.KhaledAsync(), w.Student, message: "نص خالد");
        Guid id = Id(question);
        Guid khaleds = Id(Messages(question)[0]);
        Guid hudas = Id(await WriteAsync(await w.HudaAsync(), id, "نص هدى"));

        foreach ((HttpClient other, Guid message) in new[]
        {
            (await w.HindAsync(), khaleds), (await w.HudaAsync(), khaleds), (await w.LaylaAsync(), khaleds),
            (await w.KhaledAsync(), hudas), (await w.HindAsync(), hudas), (await w.OmarAsync(), hudas), (await w.LaylaAsync(), hudas),
        })
        {
            Assert.Equal("conversations.messages.not_author", Text(await EditAsync(other, id, message, "تغيير", HttpStatusCode.Forbidden), "code"));
            Assert.Equal("conversations.messages.not_author", Text(await DeleteAsync(other, id, message, HttpStatusCode.Forbidden), "code"));
        }

        foreach (HttpClient outsider in new[]
        {
            await w.ManalAsync(), await w.CareTeamMemberAsync(), await w.ReemAsync(), await w.MaryamAsync(), await w.YaraAsync(),
        })
        {
            foreach (Guid message in new[] { khaleds, hudas })
            {
                await EditAsync(outsider, id, message, "تغيير", HttpStatusCode.NotFound);
                await DeleteAsync(outsider, id, message, HttpStatusCode.NotFound);
            }
        }

        JsonElement[] messages = Messages(await ReadConversationAsync(await w.KhaledAsync(), id));
        Assert.Equal([("نص خالد", "Normal"), ("نص هدى", "Normal")], messages.Select(m => (Text(m, "text")!, Text(m, "state")!)));
    }

    [Fact]
    public async Task AMessage_IsChangedOnlyThroughItsOwnConversation()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid message = Id(Messages(await OpenQuestionAsync(khaled, w.Student))[0]);
        Guid other = Id(await OpenQuestionAsync(khaled, w.Student));

        await EditAsync(khaled, other, message, "تغيير", HttpStatusCode.NotFound);
        await DeleteAsync(khaled, other, message, HttpStatusCode.NotFound);
        await HideAsync(await w.HudaAsync(), other, message, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ADeletedMessage_IsNotEditedDeletedOrHidden()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid message = Id(await WriteAsync(khaled, question, "نص"));
        await DeleteAsync(khaled, question, message);

        await EditAsync(khaled, question, message, "تغيير", HttpStatusCode.Conflict);
        await DeleteAsync(khaled, question, message, HttpStatusCode.Conflict);
        await HideAsync(await w.HudaAsync(), question, message, HttpStatusCode.Conflict);

        Assert.Equal("Deleted", Text(await ReadMessageAsync(khaled, question, message), "state"));
    }

    [Fact]
    public async Task EditingDeletingAndHiding_LeaveTheStatusAndTheOrder_AndTellNobody()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        JsonElement opened = await OpenQuestionAsync(khaled, w.Student);
        Guid question = Id(opened);
        Guid hidden = Id(await WriteAsync(khaled, question, "سؤال آخر"));
        Guid hudas = Id(await WriteAsync(await w.HudaAsync(), question, "رد"));
        await Factory.ProcessOutboxAsync();
        JsonElement before = Assert.Single(await MyConversationsAsync(khaled));
        long notifications = await NotificationsAsync();
        Assert.True(notifications > 0);

        // Khaled's changes would leave it waiting for a Supervisor, and Huda's for a guardian, if they counted as messages.
        await EditAsync(khaled, question, Id(Messages(opened)[0]), "تعديل");
        await DeleteAsync(khaled, question, Id(Messages(opened)[0]));
        Assert.Equal(before.GetRawText(), Assert.Single(await MyConversationsAsync(khaled)).GetRawText());
        await EditAsync(await w.HudaAsync(), question, hudas, "تعديل");
        await DeleteAsync(await w.HudaAsync(), question, hudas);
        await HideAsync(await w.HudaAsync(), question, hidden);

        await Factory.ProcessOutboxAsync();
        Assert.Equal(before.GetRawText(), Assert.Single(await MyConversationsAsync(khaled)).GetRawText());
        Assert.Equal("WaitingForGuardian", Text(await ReadConversationAsync(khaled, question), "status"));
        Assert.Equal(notifications, await NotificationsAsync());

        async Task<long> NotificationsAsync() =>
            (await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Get, "/api/v1/notifications/deliveries?pageSize=1", null, HttpStatusCode.OK))
                .GetProperty("totalCount").GetInt64();
    }

    [Fact]
    public async Task WhatASupervisorChanges_LeavesTheConversationWaitingForASupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient huda = await w.HudaAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid hudas = Id(await WriteAsync(huda, question, "رد"));
        Guid hidden = Id(await WriteAsync(khaled, question, "سؤال آخر"));
        string before = Assert.Single(await BranchInboxAsync(huda, Riyadh)).GetRawText();

        // Each would leave it waiting for a guardian, if it counted as a message.
        await EditAsync(huda, question, hudas, "تعديل");
        await StatusIsUnchangedAsync();
        await DeleteAsync(huda, question, hudas);
        await StatusIsUnchangedAsync();
        await HideAsync(huda, question, hidden);
        await StatusIsUnchangedAsync();

        async Task StatusIsUnchangedAsync()
        {
            Assert.Equal("WaitingForSupervisor", Text(await ReadConversationAsync(khaled, question), "status"));
            Assert.Equal(before, Assert.Single(await BranchInboxAsync(huda, Riyadh)).GetRawText());
        }
    }

    /// <summary>Who and when stay; the text and the files are gone.</summary>
    internal static void AssertEmptyLine(JsonElement message)
    {
        Assert.Equal(JsonValueKind.Null, message.GetProperty("text").ValueKind);
        Assert.Equal(JsonValueKind.Null, message.GetProperty("editedAt").ValueKind);
        Assert.Empty(Attachments(message));
        Assert.NotEqual(default, message.GetProperty("sentAt").GetDateTimeOffset());
        Assert.NotEqual(Guid.Empty, message.GetProperty("author").GetProperty("userId").GetGuid());
    }
}
