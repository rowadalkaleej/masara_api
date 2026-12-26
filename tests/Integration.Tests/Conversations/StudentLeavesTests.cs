using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>Once a student has left the school their conversations are closed, and everyone who had them still reads them. Khaled
/// has another child at the school here: without one they could not sign in any more.</summary>
public sealed class StudentLeavesTests(ApiFactory factory) : LiveTestBase(factory)
{
    [Theory]
    [InlineData("Withdrawn")]
    [InlineData("Transferred")]
    [InlineData("Graduated")]
    public async Task WhenTheStudentLeaves_EveryOpenConversationCloses_AndTheOthersStay(string status)
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid other = Id(await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync()));
        Guid waits = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid answered = Id(await OpenQuestionAsync(khaled, w.Student));
        await WriteAsync(await w.HudaAsync(), answered, "رد");

        await SetStatusAsync(w, w.Student, status);
        await Factory.ProcessOutboxAsync();

        foreach (Guid id in new[] { waits, answered })
        {
            Assert.Equal("Closed", await StatusAsync(w, id));
        }

        Assert.Equal("WaitingForSupervisor", await StatusAsync(w, other));
    }

    [Fact]
    public async Task WithdrawingTheEnrolment_ClosesThemToo()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient ahmed = await w.AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        JsonElement enrolment = await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{w.Student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = school.GroupA }, HttpStatusCode.Created);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/enrolments/{Id(enrolment)}/withdraw", new { }, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();

        Assert.Equal("Closed", await StatusAsync(w, id));
    }

    [Fact]
    public async Task GuardiansStillRead_ButNoLongerWriteOrOpenAny_AndAreToldOfNothing()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student, message: "سؤال خالد"));
        JsonElement message = await WriteWithFilesAsync(khaled, id, "ملف", [TestFile.Pdf()]);
        await SetStatusAsync(w, w.Student, "Withdrawn");
        await Factory.ProcessOutboxAsync();

        JsonElement read = await ReadConversationAsync(khaled, id);
        Assert.Equal(("Closed", false), (Text(read, "status"), Flag(read, "canWrite")));
        Assert.Equal(["سؤال خالد", "ملف"], Messages(read).Select(m => Text(m, "text")));
        Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(khaled, id, Id(Attachments(message)[0]))).StatusCode);
        Assert.Equal([id], (await MyConversationsAsync(khaled)).Select(Id));

        const string readOnly = "conversations.conversations.read_only";
        Assert.Equal(readOnly, Text(await WriteAsync(khaled, id, "رد", HttpStatusCode.Forbidden), "code"));
        await TypeAsync(khaled, id, HttpStatusCode.Forbidden);
        foreach ((HttpMethod method, string path, object? body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Put, "", new { text = "نص جديد" }), (HttpMethod.Post, "/delete", null),
        })
        {
            JsonElement refused = await SchoolWorld.SendAsync(khaled, method, $"{Conversations}/{id}/messages/{Id(message)}{path}", body, HttpStatusCode.Forbidden);
            Assert.Equal(readOnly, Text(refused, "code"));
        }

        await OpenQuestionAsync(khaled, w.Student, expected: HttpStatusCode.NotFound);

        // What a Supervisor adds leaves it closed: the guardian reads it, and is told live only.
        LiveClient live = await ConnectAsync(khaled);
        await WriteAsync(await w.HudaAsync(), id, "رد بعد المغادرة");
        Assert.Equal(id, (await live.SkipToAsync("messagePosted")).Guid("conversationId"));
        await Factory.ProcessOutboxAsync();
        Assert.Equal("Closed", await StatusAsync(w, id));
        Assert.Contains(Messages(await ReadConversationAsync(khaled, id)), m => Text(m, "text") == "رد بعد المغادرة");
        Assert.Empty(await ToldAsync(khaled));
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains(id.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheStaffWhoHadIt_StillRead()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student, message: "نص قديم"));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId, "Read");
        JsonElement message = await WriteWithFilesAsync(await w.KhaledAsync(), id, "ملف", [TestFile.Pdf()]);

        await SetStatusAsync(w, w.Student, "Withdrawn");
        await Factory.ProcessOutboxAsync();

        HttpClient[] ofTheBranch = [await w.SaraAsync(), await w.NoraAsync(), await w.AhmedAsync()];
        foreach (HttpClient reader in ofTheBranch.Append(await w.CareTeamMemberAsync()))
        {
            JsonElement read = await ReadConversationAsync(reader, id);
            Assert.Equal(("Closed", false), (Text(read, "status"), Flag(read, "canWrite")));
            Assert.Equal(["نص قديم", "ملف"], Messages(read).Select(m => Text(m, "text")));
            Assert.Equal(HttpStatusCode.OK, (await OpenFileAsync(reader, id, Id(Attachments(message)[0]))).StatusCode);
        }

        foreach (HttpClient reader in ofTheBranch)
        {
            Assert.Equal([id], (await BranchInboxAsync(reader, Riyadh)).Select(Id));
        }

        Assert.Equal([id], (await AddedToAsync(await w.CareTeamMemberAsync())).Select(Id));
        await AuditAsync(await w.AhmedAsync(), id);
    }

    [Fact]
    public async Task AGuardianWithoutAccess_ReadsNothing_AfterTheStudentLeftEither()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await TakeKhaledsAccessAsync(w);
        await SetStatusAsync(w, w.Student, "Withdrawn");
        await Factory.ProcessOutboxAsync();

        await ReadConversationAsync(await w.KhaledAsync(), id, HttpStatusCode.NotFound);
        Assert.Empty(await MyConversationsAsync(await w.KhaledAsync()));
    }

    [Fact]
    public async Task ASupervisorWhoIsAGuardianToo_IsASupervisorThere_OnceTheStudentLeft()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student,
            new { userId = await Factory.UserIdAsync("huda@masara.test"), link = new { relation = "Aunt", hasAccess = true } });
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await SetStatusAsync(w, w.Student, "Withdrawn");
        await Factory.ProcessOutboxAsync();

        Assert.Equal("Supervisor", Text(await WriteAsync(huda, id, "رد"), "authorRole"));
        Assert.True(Flag(await ReadConversationAsync(huda, id), "canReadAudit"));
    }

    [Fact]
    public async Task AStudentWhoIsBackBeforeItIsHandled_KeepsTheOpenConversations_AndWhatIsToldLateClosesNothing()
    {
        using ConversationWorld w = await WorldAsync();
        await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));

        await SetStatusAsync(w, w.Student, "Withdrawn");
        await SetStatusAsync(w, w.Student, "Active");
        await Factory.ProcessOutboxAsync();
        Assert.Equal("WaitingForSupervisor", await StatusAsync(w, id));

        // Closed once they leave, and open again when they are back and a guardian writes: what is told late, that the status
        // changed, does not close it.
        await SetStatusAsync(w, w.Student, "Withdrawn");
        await Factory.ProcessOutboxAsync();
        Assert.Equal("Closed", await StatusAsync(w, id));
        await SetStatusAsync(w, w.Student, "Active");
        await WriteAsync(await w.KhaledAsync(), id, "عاد الطالب");
        await Factory.ProcessOutboxAsync();
        Assert.Equal("WaitingForSupervisor", await StatusAsync(w, id));
    }

    [Fact]
    public async Task AStudentWhoIsBack_WhileClosingWaitsForAnotherChange_KeepsTheConversationOpen()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await SetStatusAsync(w, w.Student, "Withdrawn");

        // Another change has the conversation, and the student is back by the time it is done.
        await Factory.SendWhileAnotherCommitsAsync(
            "select 1 from conversations.conversations where \"Id\" = @id for update; update students.students set \"Status\" = 2 where \"Id\" = @student",
            [("id", id), ("student", w.Student)],
            async () =>
            {
                await RunInboxJobAsync();
                return new HttpResponseMessage();
            });

        Assert.Equal("WaitingForSupervisor", await StatusAsync(w, id));
    }

    [Fact]
    public async Task TheJobClosesWhatIsStillOpen_OfStudentsWhoAreNoLongerAtTheSchool_AndNotAHiddenOne()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        Guid other = Id(await OpenQuestionAsync(khaled, await w.AddKhaledsNephewInJeddahAsync()));
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        Guid hidden = Id(await OpenQuestionAsync(khaled, w.Student));
        await HideConversationAsync(await w.LaylaAsync(), hidden);
        // The outbox is not delivered: as for whoever left before conversations closed by it.
        await SetStatusAsync(w, w.Student, "Graduated");
        LiveClient hudas = await ConnectAsync(await w.HudaAsync());

        await RunInboxJobAsync();
        await RunInboxJobAsync();

        Assert.Equal("Closed", await StatusAsync(w, id));
        Assert.Equal("Closed", Text((await hudas.SkipToAsync("statusChanged")).Data, "status"));
        Assert.Equal("WaitingForSupervisor", await StatusAsync(w, other));
        Assert.Equal("WaitingForSupervisor", await StatusAsync(w, hidden));
    }

    private static async Task<string?> StatusAsync(ConversationWorld w, Guid id) => Text(await ReadConversationAsync(await w.LaylaAsync(), id), "status");
}
