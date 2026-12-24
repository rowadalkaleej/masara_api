using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>A guardian opens Questions about their child and follows them: who may, what is refused, and what every
/// guardian with access sees.</summary>
public sealed class QuestionTests(ApiFactory factory) : ConversationTestBase(factory)
{
    [Fact]
    public async Task AGuardianWithAccess_OpensAQuestion_AboutTheirChild()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);

        Guid id = Id(await OpenQuestionAsync(khaled, w.Student, "  الواجبات  ", "كيف نساعده في المنزل؟"));

        JsonElement question = await ReadConversationAsync(khaled, id);
        Assert.Equal("Question", Text(question, "kind"));
        Assert.Equal("الواجبات", Text(question, "title"));
        Assert.Equal(w.Student, question.GetProperty("student").GetProperty("id").GetGuid());
        Assert.Equal("سالم خالد محمد التجريبي", Text(question.GetProperty("student"), "fullNameAr"));
        Assert.Equal(Riyadh, question.GetProperty("branchId").GetGuid());
        Assert.Equal(w.KhaledId, question.GetProperty("openedBy").GetProperty("userId").GetGuid());
        Assert.InRange(question.GetProperty("openedAt").GetDateTimeOffset(), before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal("كيف نساعده في المنزل؟", Text(Assert.Single(Messages(question)), "text"));
    }

    [Fact]
    public async Task AQuestion_NeedsAShortTitle_AndAFirstMessage()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();

        foreach ((string? title, string? message, string field, string code) in new[]
        {
            (null, "كيف نساعده؟", "title", "validation.required"),
            ("   ", "كيف نساعده؟", "title", "validation.required"),
            (new string('ع', 151), "كيف نساعده؟", "title", "validation.max_length"),
            ("الواجبات", null, "message", "validation.required"),
            ("الواجبات", "   ", "message", "validation.required"),
        })
        {
            JsonElement refused = await SchoolWorld.SendAsync(khaled, HttpMethod.Post, $"{Conversations}/questions",
                new { studentId = w.Student, title, message }, HttpStatusCode.BadRequest);
            JsonElement error = Assert.Single(refused.GetProperty("errors").EnumerateArray());
            Assert.Equal(field, Text(error, "field"));
            Assert.Equal(code, Text(error, "code"));
        }

        Assert.Empty(await MyConversationsAsync(khaled));
    }

    [Fact]
    public async Task AGuardian_OpensAnyNumberOfQuestions_AndEachIsItsOwnConversation()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();

        Guid homework = Id(await OpenQuestionAsync(khaled, w.Student, "الواجبات", "أول"));
        Guid transport = Id(await OpenQuestionAsync(khaled, w.Student, "النقل", "ثان"));
        Guid sameTitle = Id(await OpenQuestionAsync(khaled, w.Student, "الواجبات", "ثالث"));
        await WriteAsync(khaled, homework, "إضافة");

        // The conversation written in last comes first.
        Assert.Equal([homework, sameTitle, transport], (await MyConversationsAsync(khaled)).Select(Id));
        Assert.Equal(["أول", "إضافة"], Messages(await ReadConversationAsync(khaled, homework)).Select(m => Text(m, "text")));
        Assert.Equal(["ثان"], Messages(await ReadConversationAsync(khaled, transport)).Select(m => Text(m, "text")));
        Assert.Equal(["ثالث"], Messages(await ReadConversationAsync(khaled, sameTitle)).Select(m => Text(m, "text")));
    }

    [Fact]
    public async Task AGuardiansList_HoldsOnlyTheirOwnChildren_WithStudentKindTitleAndStatus()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient maryam = await w.MaryamAsync();
        Guid salems = Id(await OpenQuestionAsync(khaled, w.Student, "الواجبات"));
        Guid fahds = Id(await OpenQuestionAsync(maryam, w.OtherStudent, "النقل"));

        JsonElement entry = Assert.Single(await MyConversationsAsync(khaled));
        Assert.Equal(salems, Id(entry));
        Assert.Equal(w.Student, Id(entry.GetProperty("student")));
        Assert.Equal("سالم خالد محمد التجريبي", Text(entry.GetProperty("student"), "fullNameAr"));
        Assert.Equal("Question", Text(entry, "kind"));
        Assert.Equal("الواجبات", Text(entry, "title"));
        Assert.Equal("WaitingForSupervisor", Text(entry, "status"));

        // Maryam is a guardian of both children, with access to one of them.
        Assert.Equal([fahds], (await MyConversationsAsync(maryam)).Select(Id));
    }

    [Fact]
    public async Task AGuardianOfTwoStudents_SeesBothInOneList_EachEntrySayingWhich()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        HttpClient khaled = await w.KhaledAsync();
        Guid salems = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid fahds = Id(await OpenQuestionAsync(khaled, w.OtherStudent));

        JsonElement[] mine = await MyConversationsAsync(khaled);
        Assert.Equal([(fahds, w.OtherStudent), (salems, w.Student)], mine.Select(c => (Id(c), Id(c.GetProperty("student")))));
        Assert.StartsWith("فهد", Text(mine[0].GetProperty("student"), "fullNameAr"), StringComparison.Ordinal);
        Assert.StartsWith("سالم", Text(mine[1].GetProperty("student"), "fullNameAr"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGuardian_CannotAskAboutAnotherFamilysChild_NorWithoutAccess()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient maryam = await w.MaryamAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));

        await OpenQuestionAsync(khaled, w.OtherStudent, expected: HttpStatusCode.NotFound);
        await OpenQuestionAsync(khaled, Guid.CreateVersion7(), expected: HttpStatusCode.NotFound);

        await OpenQuestionAsync(maryam, w.Student, expected: HttpStatusCode.NotFound);
        Assert.Empty(await MyConversationsAsync(maryam));
        await ReadConversationAsync(maryam, question, HttpStatusCode.NotFound);
        await WriteAsync(maryam, question, "رد", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WhileTheBranchIsDeactivated_AGuardianCannotAsk_UntilTheStudentIsMoved()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient maryam = await w.MaryamAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();

        JsonElement refused = await OpenQuestionAsync(khaled, w.Student, expected: HttpStatusCode.Conflict);
        Assert.Equal("conversations.questions.branch_inactive", Text(refused, "code"));

        // Only a guardian with access learns about the branch: not another child's guardian, one without access, or staff.
        foreach ((HttpClient outsider, Guid student) in new[] { (khaled, w.OtherStudent), (maryam, w.Student), (ahmed, w.Student) })
        {
            JsonElement notFound = await OpenQuestionAsync(outsider, student, expected: HttpStatusCode.NotFound);
            Assert.Equal("conversations.questions.student_not_found", Text(notFound, "code"));
        }

        await Factory.ProcessOutboxAsync();
        foreach (HttpClient guardian in new[] { khaled, await w.HindAsync() })
        {
            Assert.Empty(await MyConversationsAsync(guardian));
            Assert.Empty(await ToldAsync(guardian));
        }

        Assert.Empty(await ToldAsync(await w.LaylaAsync()));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        await Factory.ProcessOutboxAsync();

        HttpClient reem = await w.ReemAsync();
        Assert.Equal([question], (await MyConversationsAsync(khaled)).Select(Id));
        Assert.Equal([question], (await BranchInboxAsync(reem, Jeddah)).Select(Id));
        Assert.Single(await ToldAsync(reem));

        // Riyadh's Supervisors can sign in once it is active again: nothing was put in their lists meanwhile.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/activate", null, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();
        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync() })
        {
            Assert.Empty(await ToldAsync(supervisor));
        }
    }

    [Fact]
    public async Task WhileTheBranchIsDeactivated_AGuardianReadsButCannotReply_UntilTheStudentIsMoved()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient hind = await w.HindAsync();
        HttpClient layla = await w.LaylaAsync();
        HttpClient reem = await w.ReemAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student, message: "سؤال خالد"));
        // The conversation waits for the guardian, so a reply that got through would change the status.
        await WriteAsync(layla, question, "رد ليلى");
        await Factory.ProcessOutboxAsync();
        JsonElement before = Assert.Single(await MyConversationsAsync(khaled));
        Assert.Equal("WaitingForGuardian", Text(before, "status"));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient guardian in new[] { khaled, hind })
        {
            JsonElement refused = await WriteAsync(guardian, question, "رد مرفوض", HttpStatusCode.Conflict);
            Assert.Equal("conversations.questions.branch_inactive", Text(refused, "code"));
        }

        // Only who takes part learns about the branch: not a guardian without access, nor staff.
        foreach (HttpClient outsider in new[] { await w.MaryamAsync(), reem, await w.PlatformAdministratorAsync() })
        {
            JsonElement notFound = await WriteAsync(outsider, question, "رد", HttpStatusCode.NotFound);
            Assert.Equal("conversations.conversations.not_found", Text(notFound, "code"));
        }

        await Factory.ProcessOutboxAsync();
        foreach (HttpClient guardian in new[] { khaled, hind })
        {
            JsonElement read = await ReadConversationAsync(guardian, question);
            Assert.Equal(["سؤال خالد", "رد ليلى"], Messages(read).Select(m => Text(m, "text")));
            Assert.Equal("WaitingForGuardian", Text(read, "status"));
            JsonElement entry = Assert.Single(await MyConversationsAsync(guardian));
            Assert.Equal("WaitingForGuardian", Text(entry, "status"));
            Assert.Equal(LastMessageAt(before), LastMessageAt(entry));
            // Layla's reply, from before.
            Assert.Single(await ToldAsync(guardian));
        }

        Assert.Empty(await ToldAsync(layla));
        Assert.Empty(await ToldAsync(reem));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ }, HttpStatusCode.OK);
        await WriteAsync(khaled, question, "رد خالد");
        await Factory.ProcessOutboxAsync();

        Assert.Equal(["سؤال خالد", "رد ليلى", "رد خالد"], Messages(await ReadConversationAsync(reem, question)).Select(m => Text(m, "text")));
        JsonElement after = Assert.Single(await MyConversationsAsync(khaled));
        Assert.Equal("WaitingForSupervisor", Text(after, "status"));
        Assert.True(LastMessageAt(after) > LastMessageAt(before));
        Assert.Single(await ToldAsync(reem));

        // Riyadh's Supervisors can sign in once it is active again: they were told about the question, and nothing since.
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/activate", null, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();
        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.OmarAsync() })
        {
            Assert.Single(await ToldAsync(supervisor));
        }

        static DateTimeOffset LastMessageAt(JsonElement entry) => entry.GetProperty("lastMessageAt").GetDateTimeOffset();
    }

    [Fact]
    public async Task AGuardianWhoLosesAccess_LosesTheConversationAtOnce_AndGetsItBackWithTheAccess()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient ahmed = await w.AhmedAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));

        // Hind keeps access and becomes the primary guardian, so Khaled's can be taken away.
        await SetAccessAsync(ahmed, w.Student, w.HindId, new { relation = "Aunt", hasAccess = true, isPrimary = true });
        // Khaled keeps his sign-in through his other child.
        await FamilyTests.AddGuardianAsync(ahmed, w.OtherStudent, new { userId = w.KhaledId, link = new { relation = "Uncle", hasAccess = true } });
        await SetAccessAsync(ahmed, w.Student, w.KhaledId, new { relation = "Father", hasAccess = false });

        Assert.Empty(await MyConversationsAsync(khaled));
        await ReadConversationAsync(khaled, question, HttpStatusCode.NotFound);
        await WriteAsync(khaled, question, "رد", HttpStatusCode.NotFound);

        await SetAccessAsync(ahmed, w.Student, w.KhaledId, new { relation = "Father", hasAccess = true });
        Assert.Equal([question], (await MyConversationsAsync(khaled)).Select(Id));
    }

    [Fact]
    public async Task NobodyButAGuardian_OpensAQuestion()
    {
        using ConversationWorld w = await WorldAsync();

        foreach (HttpClient staff in new[]
        {
            await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.HudaAsync(), await w.ReemAsync(), await w.LaylaAsync(),
        })
        {
            await OpenQuestionAsync(staff, w.Student, expected: HttpStatusCode.Forbidden);
        }

        // The administrators hold every permission there is; they are still not guardians.
        await OpenQuestionAsync(await w.AhmedAsync(), w.Student, expected: HttpStatusCode.NotFound);
        await OpenQuestionAsync(await w.PlatformAdministratorAsync(), w.Student, expected: HttpStatusCode.NotFound);

        // Nothing was opened, and a guardian needs no switch on the student to open the first one.
        Assert.Empty(await BranchInboxAsync(await w.HudaAsync(), Riyadh));
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
    }

    [Fact]
    public async Task ASupervisorWhoIsAGuardianOfAnotherChild_OpensNoQuestionForTheBranchsStudents()
    {
        using ConversationWorld w = await WorldAsync();
        Guid huda = await Factory.UserIdAsync("huda@masara.test");
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = huda, link = new { relation = "Aunt", hasAccess = true } });

        HttpClient client = await w.HudaAsync();
        await OpenQuestionAsync(client, w.Student, expected: HttpStatusCode.NotFound);

        // About her own niece's or nephew's case she takes part as a guardian.
        JsonElement question = await OpenQuestionAsync(client, w.OtherStudent);
        Assert.Equal("Guardian", Text(Assert.Single(Messages(question)), "authorRole"));
        Assert.Equal("WaitingForSupervisor", Text(question, "status"));
    }

    [Fact]
    public async Task ConversationsNeedNoSwitch_EveryStudentHasThem()
    {
        using ConversationWorld w = await WorldAsync();

        // Neither child was prepared in any way: one is asked about by the father, the other by the mother.
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        await OpenQuestionAsync(await w.MaryamAsync(), w.OtherStudent);

        Assert.Equal(2, (await BranchInboxAsync(await w.HudaAsync(), Riyadh)).Length);
    }

    [Fact]
    public async Task TheSecondGuardianWithAccess_ReadsEveryMessage_AndWrites()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        HttpClient hind = await w.HindAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student, message: "سؤال خالد"));
        await WriteAsync(await w.HudaAsync(), question, "رد هدى");

        Assert.Equal([question], (await MyConversationsAsync(hind)).Select(Id));
        await WriteAsync(hind, question, "إضافة هند");

        foreach (HttpClient guardian in new[] { khaled, hind })
        {
            JsonElement[] messages = Messages(await ReadConversationAsync(guardian, question));
            Assert.Equal(["سؤال خالد", "رد هدى", "إضافة هند"], messages.Select(m => Text(m, "text")));
            Assert.Equal(w.HindId, messages[2].GetProperty("author").GetProperty("userId").GetGuid());
        }
    }

    [Fact]
    public async Task EveryMessage_SaysWhoWroteIt_AsWhat_AndWhen()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        DateTimeOffset before = DateTimeOffset.UtcNow.AddSeconds(-1);
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));
        await WriteAsync(await w.HudaAsync(), question, "رد هدى");
        JsonElement written = await WriteAsync(await w.LaylaAsync(), question, "رد ليلى");

        JsonElement[] messages = Messages(await ReadConversationAsync(khaled, question));

        Assert.Equal(["خالد محمد علي التجريبي", "huda", "layla"], messages.Select(m => Text(m.GetProperty("author"), "fullName")));
        Assert.Equal(["Guardian", "Supervisor", "Supervisor"], messages.Select(m => Text(m, "authorRole")));
        Assert.Equal(w.KhaledId, messages[0].GetProperty("author").GetProperty("userId").GetGuid());
        Assert.All(messages, m => Assert.InRange(m.GetProperty("sentAt").GetDateTimeOffset(), before, DateTimeOffset.UtcNow.AddSeconds(1)));

        // Writing answers with the message as it is read afterwards.
        Assert.Equal(Id(messages[2]), Id(written));
        Assert.Equal("Supervisor", Text(written, "authorRole"));
        Assert.Equal("layla", Text(written.GetProperty("author"), "fullName"));
    }

    [Fact]
    public async Task AMessage_NeedsText()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid question = Id(await OpenQuestionAsync(khaled, w.Student));

        await WriteAsync(khaled, question, "   ", HttpStatusCode.BadRequest);

        Assert.Single(Messages(await ReadConversationAsync(khaled, question)));
    }

    [Fact]
    public async Task ARecipientInTheRequest_ChangesNothing_TheQuestionGoesToTheBranchInbox()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid omar = await Factory.UserIdAsync("omar@masara.test");

        JsonElement question = await SchoolWorld.SendAsync(khaled, HttpMethod.Post, $"{Conversations}/questions",
            new { studentId = w.Student, title = "الواجبات", message = "إلى عمر", recipientId = omar, assignedTo = omar }, HttpStatusCode.Created);

        Assert.DoesNotContain(omar.ToString(), question.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal([Id(question)], (await BranchInboxAsync(await w.HudaAsync(), Riyadh)).Select(Id));
        Assert.Equal([Id(question)], (await BranchInboxAsync(await w.OmarAsync(), Riyadh)).Select(Id));
    }

    [Fact]
    public async Task EveryRoute_NeedsASignedInUser()
    {
        using HttpClient anonymous = Factory.CreateClient();
        var id = Guid.CreateVersion7();

        await OpenQuestionAsync(anonymous, id, expected: HttpStatusCode.Unauthorized);
        await ReadConversationAsync(anonymous, id, HttpStatusCode.Unauthorized);
        await WriteAsync(anonymous, id, "رد", HttpStatusCode.Unauthorized);
        await SchoolWorld.SendAsync(anonymous, HttpMethod.Get, $"{Conversations}/mine", null, HttpStatusCode.Unauthorized);
        await SchoolWorld.SendAsync(anonymous, HttpMethod.Get, $"{Conversations}/branches/{Riyadh}/inbox", null, HttpStatusCode.Unauthorized);
    }

    private static Task<JsonElement> SetAccessAsync(HttpClient client, Guid student, Guid guardian, object link) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"/api/v1/students/{student}/parents/{guardian}", new { link }, HttpStatusCode.OK);
}
