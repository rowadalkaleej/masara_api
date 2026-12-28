using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Conversations;

/// <summary>While a student is suspended their conversations are kept: the staff read them, nobody writes in them, and the guardians do not reach them.
/// Khaled has another child here, so that he still signs in.</summary>
public sealed class SuspendedStudentTests(ApiFactory factory) : ConversationTestBase(factory)
{
    private const string Suspended = "conversations.conversations.student_suspended";

    [Fact]
    public async Task TheStaffReadIt_AndDoNotWrite_AndTheGuardiansDoNotReachIt_UntilItIsLifted()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        await w.AddKhaledsNephewInJeddahAsync();
        await w.JoinCareTeamAsync(w.Student, w.CareTeamMemberId);
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student, message: "السؤال"));
        await AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId);
        Guid answer = Id(await WriteAsync(await w.HudaAsync(), id, "الرد"));

        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);
        await Factory.ProcessOutboxAsync();

        foreach (HttpClient writer in new[] { await w.HudaAsync(), await w.LaylaAsync(), await w.CareTeamMemberAsync() })
        {
            JsonElement read = await ReadConversationAsync(writer, id);
            Assert.Equal(("WaitingForGuardian", false, true), (Text(read, "status"), Flag(read, "canWrite"), Flag(read, "isStudentSuspended")));
            Assert.Equal(["السؤال", "الرد"], Messages(read).Select(m => Text(m, "text")));
            Assert.Equal(Suspended, Text(await WriteAsync(writer, id, "رسالة", HttpStatusCode.Conflict), "code"));
        }

        Assert.Equal(Suspended, Text(await EditAsync(await w.HudaAsync(), id, answer, "نص جديد", HttpStatusCode.Conflict), "code"));
        Assert.Equal(Suspended, Text(await DeleteAsync(await w.HudaAsync(), id, answer, HttpStatusCode.Conflict), "code"));

        // Who may only read is told that first.
        Assert.Equal("conversations.conversations.read_only", Text(await WriteAsync(await w.SaraAsync(), id, "رسالة", HttpStatusCode.Forbidden), "code"));

        // It is only read, by whoever might do something else in it too.
        Guid question = Id(Messages(await ReadConversationAsync(await w.HudaAsync(), id))[0]);
        JsonElement head = await ReadConversationAsync(await w.LaylaAsync(), id);
        Assert.Equal((false, false, false, false),
            (Flag(head, "canClose"), Flag(head, "canHideMessages"), Flag(head, "canManageMembers"), Flag(head, "canActOnHistory")));
        HttpClient layla = await w.LaylaAsync();
        foreach (Task<JsonElement> refused in new[]
        {
            CloseAsync(await w.HudaAsync(), id, HttpStatusCode.Conflict),
            HideAsync(await w.HudaAsync(), id, question, HttpStatusCode.Conflict),
            HideConversationAsync(layla, id, expected: HttpStatusCode.Conflict),
            CandidatesAsync(await w.HudaAsync(), id, HttpStatusCode.Conflict),
            AddMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId, expected: HttpStatusCode.Conflict),
            SetPermissionAsync(await w.HudaAsync(), id, w.CareTeamMemberId, "Read", HttpStatusCode.Conflict),
            RemoveMemberAsync(await w.HudaAsync(), id, w.CareTeamMemberId, HttpStatusCode.Conflict),
        })
        {
            Assert.Equal(Suspended, Text(await refused, "code"));
        }

        Assert.Equal("conversations.conversations.closing_not_allowed", Text(await CloseAsync(await w.SaraAsync(), id, HttpStatusCode.Forbidden), "code"));
        Assert.Equal("conversations.messages.hiding_not_allowed", Text(await HideAsync(await w.SaraAsync(), id, question, HttpStatusCode.Forbidden), "code"));
        Assert.Equal("conversations.members.not_allowed", Text(await CandidatesAsync(await w.SaraAsync(), id, HttpStatusCode.Forbidden), "code"));
        Assert.Equal("conversations.history.not_allowed", Text(await HideConversationAsync(await w.HudaAsync(), id, expected: HttpStatusCode.Forbidden), "code"));

        await ReadConversationAsync(khaled, id, HttpStatusCode.NotFound);
        await WriteAsync(khaled, id, "رسالة", HttpStatusCode.NotFound);
        await OpenQuestionAsync(khaled, w.Student, expected: HttpStatusCode.NotFound);
        Assert.Empty(await MyConversationsAsync(khaled));

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);

        Assert.Equal([id], (await MyConversationsAsync(khaled)).Select(Id));
        JsonElement after = await ReadConversationAsync(await w.HudaAsync(), id);
        Assert.Equal(("WaitingForGuardian", true, false), (Text(after, "status"), Flag(after, "canWrite"), after.TryGetProperty("isStudentSuspended", out _)));
        await WriteAsync(khaled, id, "شكراً");
        await WriteAsync(await w.HudaAsync(), id, "أهلاً");
        await CloseAsync(await w.HudaAsync(), id);
    }

    /// <summary>A guardian of a student who left still reads. Not while the suspension stands, which leaving does not end.</summary>
    [Fact]
    public async Task OnceTheStudentLeft_TheGuardiansReadOnlyWhenItIsLifted()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);
        await SetStatusAsync(w, w.Student, "Withdrawn");
        await Factory.ProcessOutboxAsync();

        await ReadConversationAsync(khaled, id, HttpStatusCode.NotFound);
        Assert.Empty(await MyConversationsAsync(khaled));
        Assert.Equal(Suspended, Text(await WriteAsync(await w.HudaAsync(), id, "رسالة", HttpStatusCode.Conflict), "code"));

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);

        Assert.False(Flag(await ReadConversationAsync(khaled, id), "canWrite"));
        await WriteAsync(await w.HudaAsync(), id, "رسالة");
    }

    /// <summary>Huda is a Supervisor of the branch, and becomes a guardian of the student.</summary>
    [Fact]
    public async Task WhoIsAlsoOnTheStaff_KeepsWhatTheyWereToldAsStaff()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient huda = await w.HudaAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await Factory.ProcessOutboxAsync();
        Guid asSupervisor = Id(Assert.Single(await ToldAsync(huda)));
        await FamilyTests.AddGuardianAsync(await w.AhmedAsync(), w.Student, new { userId = w.HudaId, link = new { relation = "Aunt", hasAccess = true } });
        await WriteAsync(await w.OmarAsync(), id, "رد عمر");
        await Factory.ProcessOutboxAsync();
        Assert.Equal(2, (await ToldAsync(huda)).Length);

        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);

        Assert.Equal([asSupervisor], (await ToldAsync(huda)).Select(Id));
        Assert.Empty(await ToldAsync(huda, "students.parent_linked"));
        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        Assert.Equal(2, (await ToldAsync(huda)).Length);
    }

    [Fact]
    public async Task AGuardianIsToldOfNoMessage_AlsoOfOneFromJustBefore_AndTheOldOnesAreHiddenMeanwhile()
    {
        using ConversationWorld w = await WorldAsync();
        HttpClient khaled = await w.KhaledAsync();
        await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(khaled, w.Student));
        await WriteAsync(await w.HudaAsync(), id, "الرد الأول");
        await Factory.ProcessOutboxAsync();
        Assert.Single(await ToldAsync(khaled));
        Factory.Console.Clear();

        await WriteAsync(await w.HudaAsync(), id, "الرد الثاني");
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);
        await Factory.ProcessOutboxAsync();

        Assert.Empty(await ToldAsync(khaled));
        Assert.DoesNotContain(Factory.Console.Lines, l => l.Contains(id.ToString(), StringComparison.Ordinal));
        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        Assert.Single(await ToldAsync(khaled));
        Assert.Equal(3, Messages(await ReadConversationAsync(khaled, id)).Length);
    }

    /// <summary>A guardian cannot answer meanwhile, so the 14 days do not run out, and start again when the guardian can.</summary>
    [Fact]
    public async Task OneThatWaitsForAGuardian_IsNotClosedMeanwhile_AndHasTheWholeTimeOnceItIsLifted()
    {
        using ConversationWorld w = await WorldAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        await WriteAsync(await w.HudaAsync(), id, "رد");
        w.MoveOn(TimeSpan.FromDays(10));
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);

        w.MoveOn(TimeSpan.FromDays(30));
        await RunInboxJobAsync();
        await StatusIsAsync("WaitingForGuardian");

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        w.MoveOn(TimeSpan.FromDays(13));
        await RunInboxJobAsync();
        await StatusIsAsync("WaitingForGuardian");
        w.MoveOn(TimeSpan.FromDays(1));
        await RunInboxJobAsync();
        await StatusIsAsync("Closed");

        async Task StatusIsAsync(string expected) => Assert.Equal(expected, Text(await ReadConversationAsync(await w.LaylaAsync(), id), "status"));
    }

    /// <summary>A Supervisor cannot answer meanwhile either. School is from Sunday to Thursday, and the response time two working days.</summary>
    [Fact]
    public async Task OneThatWaitsForASupervisor_IsNotOverdueMeanwhile_AndCountsAnewOnceItIsLifted()
    {
        using ConversationWorld w = await WorldAsync();
        w.MoveTo(DayOfWeek.Sunday, 10);
        await OpenQuestionAsync(await w.KhaledAsync(), w.Student);
        w.MoveTo(DayOfWeek.Tuesday, 11);
        Assert.True(await IsOverdueAsync());
        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);
        Assert.False(await IsOverdueAsync());

        w.MoveTo(DayOfWeek.Wednesday, 11);
        await RunInboxJobAsync();
        await Factory.ProcessOutboxAsync();
        Assert.Empty(await ToldAsync(await w.HudaAsync(), "conversations.overdue"));

        await Suspending.LiftAsync(await w.AhmedAsync(), w.Student);
        w.MoveTo(DayOfWeek.Thursday, 12);
        Assert.False(await IsOverdueAsync());
        w.MoveTo(DayOfWeek.Sunday, 12);
        Assert.True(await IsOverdueAsync());

        async Task<bool> IsOverdueAsync() => Flag(Assert.Single(await BranchInboxAsync(await w.HudaAsync(), Riyadh)), "isOverdue");
    }

    [Fact]
    public async Task AConversation_IsMovedNeitherToNorFromASuspendedStudent()
    {
        using ConversationWorld w = await WorldAsync();
        Guid nephew = await w.AddKhaledsNephewInJeddahAsync();
        Guid id = Id(await OpenQuestionAsync(await w.KhaledAsync(), nephew));
        Guid ofTheSuspended = Id(await OpenQuestionAsync(await w.KhaledAsync(), w.Student));
        Assert.Equal([w.Student], (await MoveCandidatesAsync(await w.LaylaAsync(), id)).EnumerateArray().Select(Id));

        await Suspending.SuspendAsync(await w.AhmedAsync(), w.Student);

        Assert.Empty((await MoveCandidatesAsync(await w.LaylaAsync(), id)).EnumerateArray());
        Assert.Equal(Suspended, Text(await MoveAsync(await w.LaylaAsync(), id, w.Student, expected: HttpStatusCode.Conflict), "code"));
        Assert.Equal(Suspended, Text(await MoveAsync(await w.LaylaAsync(), ofTheSuspended, nephew, expected: HttpStatusCode.Conflict), "code"));
        Assert.Equal(Suspended, Text(await MoveCandidatesAsync(await w.LaylaAsync(), ofTheSuspended, HttpStatusCode.Conflict), "code"));
        Assert.Equal("conversations.history.student_not_allowed",
            Text(await MoveAsync(await w.LaylaAsync(), id, w.OtherStudent, expected: HttpStatusCode.Conflict), "code"));
    }
}
