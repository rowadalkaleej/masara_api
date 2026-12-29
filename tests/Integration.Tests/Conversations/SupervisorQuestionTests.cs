using System.Net;
using System.Text.Json;
using Integration.Tests.Configuration;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>A Supervisor starts a conversation with the guardians of a student: a Question from the other side.</summary>
public sealed class SupervisorQuestionTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private const string Start = $"{Conversations}/questions/to-guardians";
    private const string Codes = "conversations.questions";

    [Fact]
    public async Task ASupervisorOfTheBranchAndTheHeadSupervisor_StartOne_WhichWaitsForTheGuardians()
    {
        using ConversationWorld w = await WorldAsync();
        foreach (HttpClient supervisor in new[] { await w.HudaAsync(), await w.LaylaAsync() })
        {
            JsonElement student = await StudentAsync(supervisor, w.Student);
            Assert.Equal((w.Student, "سالم خالد محمد التجريبي"), (Id(student), Text(student, "fullNameAr")));

            JsonElement opened = await StartAsync(supervisor, w.Student, " موعد الزيارة ", " هل يناسبكم الأحد؟ ");

            Assert.Equal(("Question", "WaitingForGuardian", "موعد الزيارة"), (Text(opened, "kind"), Text(opened, "status"), Text(opened, "title")));
            JsonElement read = await ReadConversationAsync(await w.HindAsync(), Id(opened));
            Assert.Equal("Supervisor", Text(Assert.Single(Messages(read)), "authorRole"));
            Assert.True(Flag(read, "canWrite"));
        }

        Assert.Equal(2, (await MyConversationsAsync(await w.KhaledAsync())).Length);
        Assert.Equal(2, (await BranchInboxAsync(await w.OmarAsync(), Riyadh)).Length);
        Assert.Empty(await MyConversationsAsync(await w.MaryamAsync()));
    }

    [Fact]
    public async Task FromThenOn_ItFollowsTheRulesOfAQuestion()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await StartAsync(await w.HudaAsync(), w.Student));

        await WriteAsync(await w.KhaledAsync(), id, "نعم");
        Assert.Equal("WaitingForSupervisor", Text(await ReadConversationAsync(await w.HudaAsync(), id), "status"));
        await WriteAsync(await w.OmarAsync(), id, "شكرا");
        Assert.Equal("WaitingForGuardian", Text(await ReadConversationAsync(await w.HudaAsync(), id), "status"));

        // Nobody answers for 14 days.
        w.MoveOn(TimeSpan.FromDays(14));
        await RunInboxJobAsync();
        Assert.Equal("Closed", Text(await ReadConversationAsync(await w.HudaAsync(), id), "status"));
        await WriteAsync(await w.KhaledAsync(), id, "سؤال آخر");
        Assert.Equal("WaitingForSupervisor", Text(await ReadConversationAsync(await w.HudaAsync(), id), "status"));
    }

    [Fact]
    public async Task ItTakesFiles_AndNeedsATitle_AndAMessageOrAFile()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        string student = w.Student.ToString();

        // With a file no text is needed.
        JsonElement opened = await PostFormAsync(huda, Start, [("studentId", student), ("title", "صورة")], [TestFile.Image()], HttpStatusCode.Created);
        JsonElement file = Assert.Single(Attachments(Assert.Single(Messages(await ReadConversationAsync(await w.KhaledAsync(), Id(opened))))));
        using HttpResponseMessage content = await OpenFileAsync(await w.KhaledAsync(), Id(opened), Id(file));
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);

        foreach ((string title, string message, string field) in new[]
        {
            (" ", "نص", "title"), (new string('ع', 151), "نص", "title"), ("عنوان", " ", "message"), ("عنوان", new string('ع', 4001), "message"),
        })
        {
            JsonElement refused = await StartAsync(huda, w.Student, title, message, HttpStatusCode.BadRequest);
            Assert.Equal(field, Text(Assert.Single(refused.GetProperty("errors").EnumerateArray()), "field"));
        }

        TestFile[] tooMany = [.. Enumerable.Range(0, 6).Select(_ => TestFile.Image())];
        await PostFormAsync(huda, Start, [("studentId", student), ("title", "ملفات")], tooMany, HttpStatusCode.BadRequest);
        Assert.Single(await BranchInboxAsync(huda, Riyadh));
    }

    [Fact]
    public async Task EachGuardianWithAccess_IsToldOnce_AsOfAMessageOfASupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        await Factory.ProcessOutboxAsync();
        Factory.Console.Clear();
        Guid id = Id(await StartAsync(await w.HudaAsync(), w.Student, "عنوان سري", "نص سري"));
        await Factory.ProcessOutboxAsync();
        string[] sent = [.. Factory.Console.Lines.Where(l => l.Contains(id.ToString(), StringComparison.Ordinal))];

        foreach (HttpClient guardian in new[] { await w.KhaledAsync(), await w.HindAsync() })
        {
            Assert.Equal($"/conversations/{id}", Text(Assert.Single(await ToldAsync(guardian)), "link"));
        }

        Assert.Equal(2, sent.Length);
        Assert.All(sent, l => Assert.DoesNotContain("سري", l, StringComparison.Ordinal));
        foreach (HttpClient other in new[] { await w.MaryamAsync(), await w.HudaAsync(), await w.OmarAsync(), await w.LaylaAsync() })
        {
            Assert.Empty(await ToldAsync(other));
        }
    }

    /// <summary>The Head Supervisor follows what they started, and not what Huda did.</summary>
    [Fact]
    public async Task TheHeadSupervisor_IsToldOfTheAnswer_ToOneThatTheyStarted()
    {
        using ConversationWorld w = await WorldAsync();
        Guid own = Id(await StartAsync(await w.LaylaAsync(), w.Student));
        Guid hudas = Id(await StartAsync(await w.HudaAsync(), w.Student));
        await WriteAsync(await w.KhaledAsync(), own, "نعم");
        await WriteAsync(await w.KhaledAsync(), hudas, "نعم");
        await Factory.ProcessOutboxAsync();

        Assert.Equal($"/conversations/{own}", Text(Assert.Single(await ToldAsync(await w.LaylaAsync())), "link"));
    }

    [Fact]
    public async Task EveryOtherRole_IsRefused_AndWhoDoesNotKnowTheStudent_FindsNone()
    {
        using ConversationWorld w = await WorldAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);

        foreach (HttpClient other in new[] { await w.KhaledAsync(), await w.CareTeamMemberAsync(), await w.SaraAsync(), await w.NoraAsync(), await w.AhmedAsync() })
        {
            await AssertRefusedAsync(other, w.Student, HttpStatusCode.Forbidden, $"{Codes}.starting_not_allowed");
        }

        // Reem is a Supervisor in Jeddah.
        foreach (HttpClient outsider in new[] { await w.ReemAsync(), await w.MaryamAsync(), await w.PlatformAdministratorAsync() })
        {
            await AssertRefusedAsync(outsider, w.Student, HttpStatusCode.NotFound, $"{Codes}.student_not_found");
        }

        await AssertRefusedAsync(await w.HudaAsync(), Guid.CreateVersion7(), HttpStatusCode.NotFound, $"{Codes}.student_not_found");

        // The route of the guardians stays theirs.
        await OpenQuestionAsync(await w.HudaAsync(), w.Student, expected: HttpStatusCode.Forbidden);
        Assert.Empty(await BranchInboxAsync(await w.HudaAsync(), Riyadh));
    }

    [Fact]
    public async Task WhileTheStudentIsSuspended_NoneIsStarted()
    {
        using ConversationWorld w = await WorldAsync();
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);
        await AssertRefusedAsync(await w.HudaAsync(), w.Student, HttpStatusCode.Conflict, "conversations.conversations.student_suspended");

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        await StartAsync(await w.HudaAsync(), w.Student);
    }

    [Fact]
    public async Task ForAStudentWhoLeft_NoneIsStarted()
    {
        using ConversationWorld w = await WorldAsync();
        await SetStatusAsync(w, w.Student, "Withdrawn");
        await AssertRefusedAsync(await w.HudaAsync(), w.Student, HttpStatusCode.Conflict, $"{Codes}.student_left");
    }

    [Fact]
    public async Task WhileTheGuardianPortalIsClosed_NoneIsStarted()
    {
        using ConversationWorld w = await WorldAsync();
        await GuardianPortal.CloseAsync(await w.LaylaAsync());
        await AssertRefusedAsync(await w.HudaAsync(), w.Student, HttpStatusCode.Conflict, $"{Codes}.portal_closed");

        await GuardianPortal.OpenAsync(await w.LaylaAsync());
        await StartAsync(await w.HudaAsync(), w.Student);
    }

    /// <summary>A deactivated branch is out of reach of the Supervisors, as for everything about its students.</summary>
    [Fact]
    public async Task WhileTheBranchIsDeactivated_NoneIsStarted()
    {
        using ConversationWorld w = await WorldAsync();
        // Whoever can work nowhere any more is signed out, so she has another branch.
        await AssignAsync(await w.AhmedAsync(), w.HudaId, await Factory.RoleIdAsync(ConversationWorld.Supervisor), w.Jeddah);
        HttpClient huda = await w.HudaAsync();
        HttpClient layla = await w.LaylaAsync();
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/organization/branches/{Riyadh}/deactivate", null, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();

        // Huda still works in the branch, which nobody can any more: she is refused before the student is looked for.
        await AssertRefusedAsync(huda, w.Student, HttpStatusCode.Forbidden, "identity.scope.branch_not_accessible");
        huda.WorkIn(null);
        foreach (HttpClient supervisor in new[] { huda, layla })
        {
            await AssertRefusedAsync(supervisor, w.Student, HttpStatusCode.NotFound, $"{Codes}.student_not_found");
        }

        Assert.Equal(0, await Factory.ScalarAsync<long>("select count(*) from conversations.conversations"));
    }

    [Fact]
    public async Task WithoutAGuardianWhoCanSignIn_NoneIsStarted_AndNoFileIsStored()
    {
        using ConversationWorld w = await WorldAsync();
        await DeactivateAsync(w, w.KhaledId);
        // Hind still signs in.
        await StudentAsync(await w.HudaAsync(), w.Student);
        await DeactivateAsync(w, w.HindId);

        // Maryam has an account, and no access.
        await AssertRefusedAsync(await w.HudaAsync(), w.Student, HttpStatusCode.Conflict, $"{Codes}.no_guardian");
        string[] before = Stored();
        JsonElement refused = await PostFormAsync(
            await w.HudaAsync(), Start, [("studentId", w.Student.ToString()), ("title", "صورة")], [TestFile.Image()], HttpStatusCode.Conflict);
        Assert.Equal($"{Codes}.no_guardian", Text(refused, "code"));
        Assert.Equal(before, Stored());
        Assert.Empty(await BranchInboxAsync(await w.HudaAsync(), Riyadh));

        string[] Stored() => Directory.Exists(Factory.FilesFolder) ? Directory.GetFiles(Factory.FilesFolder, "*", SearchOption.AllDirectories) : [];
    }

    [Fact]
    public async Task ASupervisorWhoIsTheOnlyGuardian_DoesNotWriteToThemselves()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        await DeactivateAsync(w, w.KhaledId);
        await DeactivateAsync(w, w.HindId);

        await AssertRefusedAsync(await w.HudaAsync(), w.Student, HttpStatusCode.Conflict, $"{Codes}.no_guardian");

        // For Omar she is a guardian who can read it.
        await StartAsync(await w.OmarAsync(), w.Student);
    }

    /// <summary>Huda has a child here too. That says nothing about whom she wrote to as a Supervisor.</summary>
    [Fact]
    public async Task ItIsNotMovedToAChildOfTheSupervisor()
    {
        using ConversationWorld w = await WorldAsync();
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.OtherStudent, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        Guid id = Id(await StartAsync(await w.HudaAsync(), w.Student));

        Assert.Empty((await MoveCandidatesAsync(await w.LaylaAsync(), id)).EnumerateArray());
        JsonElement refused = await MoveAsync(await w.LaylaAsync(), id, w.OtherStudent, expected: HttpStatusCode.Conflict);
        Assert.Equal("conversations.history.student_not_allowed", Text(refused, "code"));
    }

    private static async Task DeactivateAsync(ConversationWorld w, Guid userId) =>
        await SchoolWorld.SendAsync(await w.AhmedAsync(), HttpMethod.Post, $"/api/v1/identity/users/{userId}/deactivate", null, HttpStatusCode.NoContent);

    private static Task<JsonElement> StudentAsync(HttpClient client, Guid studentId, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Start}?studentId={studentId}", null, expected);

    private static Task<JsonElement> StartAsync(
        HttpClient client, Guid studentId, string title = "موعد الزيارة", string message = "هل يناسبكم الأحد؟", HttpStatusCode expected = HttpStatusCode.Created) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, Start, new { studentId, title, message }, expected);

    /// <summary>The page asks before anything is written, and gets the same answer.</summary>
    private static async Task AssertRefusedAsync(HttpClient client, Guid studentId, HttpStatusCode status, string code)
    {
        Assert.Equal(code, Text(await StudentAsync(client, studentId, status), "code"));
        Assert.Equal(code, Text(await StartAsync(client, studentId, expected: status), "code"));
    }
}
