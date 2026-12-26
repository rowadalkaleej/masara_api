using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Enrolments and scores that are saved at the same moment as a change of their year or its terms: each is decided on
/// what the one before it saved. So a completed year stays as it was when it was completed, and a term that a student uses
/// stays.</summary>
public sealed class ConcurrentStudentYearTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/students";
    private const string Education = "/api/v1/education";
    private const string HoldKey = "select pg_advisory_xact_lock(@key)";

    /// <summary>What each command saves in, by command.</summary>
    private static readonly Dictionary<string, string> Tables = new()
    {
        ["enrol"] = "enrolments", ["correct"] = "enrolments", ["move"] = "enrolments", ["transfer"] = "enrolments", ["withdraw"] = "enrolments",
        ["save marks"] = "subject_scores", ["save levels"] = "subject_term_levels",
    };

    private SchoolWorld w = null!;
    private Guid student;
    private Guid enrolment;

    /// <summary>Every command that saves an enrolment or scores in an open year only.</summary>
    public static TheoryData<string> Commands => new("enrol", "correct", "move", "transfer", "save marks", "save levels");

    /// <summary>The four ways in which a student uses a term.</summary>
    public static TheoryData<string> Uses => new("enrol", "withdraw", "save marks", "save levels");

    // ---------------------------------------------------------------- the year is completed

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task ACommandSentWhileItsYearIsCompleted_IsRefused_AndSavesNothing(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, command, null);
        string before = await RowsAsync();

        HttpResponseMessage[] responses = await HoldingTheYearAsync(() => CompleteAsync(ahmed), send);

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.enrolments.year_closed", Task.FromResult(responses[1]));
        Assert.Equal(before, await RowsAsync());
    }

    /// <summary>The command has checked the year and is about to save: nobody completes the year in between.</summary>
    [Theory]
    [MemberData(nameof(Commands))]
    [InlineData("withdraw")]
    public async Task AYearCompletedWhileACommandSaves_IsCompletedAfterIt(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, command, null);
        string before = await RowsAsync();

        HttpResponseMessage[] responses = await HoldingTheTableAsync(command, send, () => CompleteAsync(ahmed));

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        Assert.NotEqual(before, await RowsAsync());
        Assert.Equal("Completed", (await responses[1].ReadAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task AStudentIsWithdrawn_AlsoWhenTheYearIsCompletedFirst()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, "withdraw", null);

        HttpResponseMessage[] responses = await HoldingTheYearAsync(() => CompleteAsync(ahmed), send);

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        Assert.Equal("Withdrawn", (await responses[1].ReadAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task InAClosedYear_ACallerWithoutAccess_IsToldThatNothingWasFound()
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareAsync(ahmed, "correct", null);
        Guid other = await RegisterAsync(ahmed, "1500000002");
        await AssertSavedAsync(await CompleteAsync(ahmed));
        // Noura is a teacher of Riyadh without assignments, and may not enrol.
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);

        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.students.not_found", EnrolAsync(noura, other));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.enrolments.not_found", MoveAsync(noura, w.GroupB));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.enrolments.not_found", WithdrawAsync(noura, null));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "students.transfer.not_allowed", TransferAsync(noura, null));
        await AssertRefusedAsync(HttpStatusCode.NotFound, "students.scores.sheet_not_found", SaveAsync(noura, w.G1Math, w.T2, null));
        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.enrolments.year_closed", TransferAsync(ahmed, null));
    }

    // ---------------------------------------------------------------- a term is deleted

    [Theory]
    [MemberData(nameof(Uses))]
    public async Task ATermThatAStudentUses_IsNotDeleted(string use)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, use, w => w.T3);
        await AssertSavedAsync(await send());

        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.in_use", DeleteTermAsync(ahmed, w.T3));
    }

    [Theory]
    [MemberData(nameof(Uses))]
    public async Task ATermDeletedWhileAStudentStartsToUseIt_IsInUse(string use)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, use, w => w.T3);

        HttpResponseMessage[] responses = await HoldingTheTableAsync(use, send, () => DeleteTermAsync(ahmed, w.T3));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.in_use", Task.FromResult(responses[1]));
    }

    [Theory]
    [InlineData("enrol", HttpStatusCode.BadRequest, "students.enrolments.term_invalid")]
    [InlineData("move", HttpStatusCode.BadRequest, "students.enrolments.term_invalid")]
    [InlineData("transfer", HttpStatusCode.BadRequest, "students.enrolments.term_invalid")]
    [InlineData("withdraw", HttpStatusCode.BadRequest, "students.enrolments.term_invalid")]
    [InlineData("save marks", HttpStatusCode.NotFound, "students.scores.sheet_not_found")]
    [InlineData("save levels", HttpStatusCode.NotFound, "students.scores.sheet_not_found")]
    public async Task ACommandSentWhileItsTermIsDeleted_IsRefusedForTheTerm(string command, HttpStatusCode status, string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, command, w => w.T3);
        string before = await RowsAsync();

        HttpResponseMessage[] responses = await HoldingTheYearAsync(() => DeleteTermAsync(ahmed, w.T3), send);

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(status, code, Task.FromResult(responses[1]));
        Assert.Equal(before, await RowsAsync());
    }

    // ---------------------------------------------------------------- what else changes while a command waits for the year

    [Theory]
    [InlineData("enrol", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.students.not_found")]
    [InlineData("enrol", "update education.groups set \"Status\" = 2", HttpStatusCode.BadRequest, "students.enrolments.group_invalid")]
    [InlineData("enrol", "delete from students.student_guardians", HttpStatusCode.Conflict, "students.guardians.required")]
    [InlineData("move", "delete from students.enrolments", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    [InlineData("move", "update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", HttpStatusCode.Conflict, "students.enrolments.ended")]
    [InlineData("move", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    [InlineData("move", "update education.groups set \"Status\" = 2", HttpStatusCode.BadRequest, "students.enrolments.group_invalid")]
    [InlineData("withdraw", "delete from students.enrolments", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    [InlineData("withdraw", "update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", HttpStatusCode.Conflict, "students.enrolments.ended")]
    [InlineData("withdraw", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    public async Task AnEnrolmentIsDecidedOnWhatIsThereAfterTheWait(string command, string change, HttpStatusCode status, string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        // Sara manages Riyadh only: a student who has left it is not there for Sara.
        using HttpClient sara = await SaraAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, command, null, sara);

        await AssertRefusedAsync(status, code, ChangedWhileItWaitsAsync(change, send));
    }

    [Theory]
    [InlineData("update students.students set \"BranchId\" = @jeddah", "students.transfer.same_branch")]
    [InlineData("update organization.branches set \"IsActive\" = false where \"Id\" = @jeddah", "students.students.branch_invalid")]
    [InlineData("update education.groups set \"Status\" = 2", "students.enrolments.group_invalid")]
    public async Task ATransferIsDecidedOnWhatIsThereAfterTheWait(string change, string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, "transfer", null);

        await AssertRefusedAsync(HttpStatusCode.BadRequest, code, ChangedWhileItWaitsAsync(change, send));
    }

    [Fact]
    public async Task AStudentWithdrawnWhileTheTransferWaits_StaysWithdrawnInTheOldBranch()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, "transfer", null);

        await AssertSavedAsync(await ChangedWhileItWaitsAsync("update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", send));

        Assert.Equal((short)3, await Factory.ScalarAsync<short>("select \"Status\" from students.enrolments where \"Id\" = @id", ("id", enrolment)));
    }

    [Fact]
    public async Task AnEnrolmentThatRunsOnAfterTheWait_Overlaps()
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareAsync(ahmed, "withdraw", null);
        await AssertSavedAsync(await WithdrawAsync(ahmed, w.T2));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.enrolments.overlap",
            ChangedWhileItWaitsAsync("update students.enrolments set \"EndTermId\" = null", () => EnrolAsync(ahmed, student, w.T3)));
    }

    [Theory]
    [InlineData("save marks", "update education.groups set \"GradeId\" = @g2", HttpStatusCode.NotFound, "students.scores.sheet_not_found")]
    [InlineData("save marks", "update education.grade_subject_components set \"MaxMark\" = 5", HttpStatusCode.BadRequest, "validation.failed")]
    [InlineData("save marks", "delete from education.teaching_assignments", HttpStatusCode.NotFound, "students.scores.sheet_not_found")]
    [InlineData("save marks", "update students.enrolments set \"EndTermId\" = \"StartTermId\"", HttpStatusCode.BadRequest, "validation.failed")]
    [InlineData("save marks", "update students.subject_scores set \"Status\" = 3", HttpStatusCode.Forbidden, "students.scores.not_allowed")]
    [InlineData("save levels", "update students.subject_term_levels set \"Status\" = 3", HttpStatusCode.Forbidden, "students.scores.not_allowed")]
    [InlineData("save levels", "delete from students.mastery_levels where \"Code\" <> 'outstanding'", HttpStatusCode.BadRequest, "validation.failed")]
    public async Task ScoresAreDecidedOnWhatIsThereAfterTheWait(string command, string change, HttpStatusCode status, string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> first = await PrepareAsync(ahmed, command, w => w.T3);
        await AssertSavedAsync(await first());
        // Noura enters the scores of her own subjects, and does not approve them.
        Guid subject = command == "save marks" ? w.G1Math : w.G1Science;
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/branches/{Riyadh}/assignments",
            new { userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = subject, role = "Lead" }, HttpStatusCode.Created);
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        Func<Task<HttpResponseMessage>> send = await SheetAsync(noura, subject, w.T3, second: true);

        await AssertRefusedAsync(status, code, ChangedWhileItWaitsAsync(change, send));
    }

    // ---------------------------------------------------------------- who waits for whom

    [Fact]
    public async Task TwoStudentsAreEnrolledInOneYear_WithoutWaitingForEachOther()
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareAsync(ahmed, "enrol", null);
        Guid second = await RegisterAsync(ahmed, "1500000002");

        // The first one has the year and waits for its own student. The second one gets its answer meanwhile.
        HttpResponseMessage? other = null;
        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.students where \"Id\" = @id for update", [("id", student)],
            () => EnrolAsync(ahmed, student),
            async () =>
            {
                other = await EnrolAsync(ahmed, second);
                Assert.Equal(1, await Factory.WaitingRequestsAsync());
                return await CompleteAsync(ahmed);
            });

        await AssertSavedAsync(other!);
        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
    }

    // ---------------------------------------------------------------- the requests

    /// <summary>Makes the school and what the command needs, and returns the request.</summary>
    /// <param name="term">The term that the command names; null leaves the choice to it (for scores, the current one).</param>
    /// <param name="caller">Who sends the command, when that is not <paramref name="ahmed"/>.</param>
    private async Task<Func<Task<HttpResponseMessage>>> PrepareAsync(HttpClient ahmed, string command, Func<SchoolWorld, Guid>? term, HttpClient? caller = null)
    {
        w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        student = await RegisterAsync(ahmed, "1500000001");
        HttpClient client = caller ?? ahmed;
        Guid? named = term?.Invoke(w);
        if (command == "enrol")
        {
            return () => EnrolAsync(client, student, named);
        }

        HttpResponseMessage enrolled = await EnrolAsync(ahmed, student);
        await AssertSavedAsync(enrolled);
        enrolment = (await enrolled.ReadAsync<JsonElement>()).GetProperty("id").GetGuid();
        switch (command)
        {
            case "correct":
                return () => MoveAsync(client, w.GroupB);
            case "move":
                return () => MoveAsync(client, w.GroupB, w.T3);
            case "transfer":
                return () => TransferAsync(client, named);
            case "withdraw":
                return () => WithdrawAsync(client, named);
            case "save marks":
                await ScaleAsync(ahmed, w.G1Math, new
                {
                    maxMark = 100,
                    passMark = 60,
                    components = new[] { (1, 30), (2, 30), (3, 40) }.Select(c => new { termSequence = c.Item1, nameAr = "درجة", nameEn = "Mark", maxMark = c.Item2 }),
                });
                return await SheetAsync(client, w.G1Math, named ?? w.T2);
            case "save levels":
                await ScaleAsync(ahmed, w.G1Science, new { maxMark = 100, passMark = 60, resultLayout = "MasteryLevels" });
                return await SheetAsync(client, w.G1Science, named ?? w.T2);
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command, null);
        }
    }

    private async Task<Guid> RegisterAsync(HttpClient client, string idNumber) =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, Riyadh, await StudentFileTests.SaudiAsync(client), idNumber)).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> EnrolAsync(HttpClient client, Guid of, Guid? start = null) => client.PostAsJsonAsync(
        TestApi.Url($"{Api}/{of}/enrolments"), new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId = start });

    private Task<HttpResponseMessage> MoveAsync(HttpClient client, Guid group, Guid? from = null) =>
        client.PostAsJsonAsync(TestApi.Url($"{Api}/enrolments/{enrolment}/move"), new { groupId = group, fromTermId = from });

    private Task<HttpResponseMessage> WithdrawAsync(HttpClient client, Guid? last) =>
        client.PostAsJsonAsync(TestApi.Url($"{Api}/enrolments/{enrolment}/withdraw"), new { lastTermId = last });

    private Task<HttpResponseMessage> TransferAsync(HttpClient client, Guid? from) => client.PostAsJsonAsync(
        TestApi.Url($"{Api}/{student}/transfer"), new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ, fromTermId = from });

    private static Task ScaleAsync(HttpClient client, Guid subject, object scale) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Education}/grade-subjects/{subject}/scale", scale, HttpStatusCode.OK);

    /// <summary>Saves a mark of 10 or the level "outstanding"; for <paramref name="second"/>, a mark of 20 or another level.</summary>
    private async Task<Func<Task<HttpResponseMessage>>> SheetAsync(HttpClient client, Guid subject, Guid term, bool second = false)
    {
        if (subject == w.G1Science)
        {
            JsonElement levels = await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Api}/lists/mastery-levels", null, HttpStatusCode.OK);
            Guid level = levels.EnumerateArray().First(l => l.GetProperty("code").GetString() == "outstanding" != second).GetProperty("id").GetGuid();
            return () => SaveAsync(client, subject, term, 1, new { enrolmentId = enrolment, masteryLevelId = level });
        }

        JsonElement sheet = await SchoolWorld.SendAsync(client, HttpMethod.Get,
            $"{Api}/score-sheets?groupId={w.GroupA}&termId={term}&gradeSubjectId={subject}", null, HttpStatusCode.OK);
        Guid component = sheet.GetProperty("components")[0].GetProperty("id").GetGuid();
        return () => SaveAsync(client, subject, term, null, new { enrolmentId = enrolment, componentId = component, mark = second ? 20 : 10 });
    }

    private Task<HttpResponseMessage> SaveAsync(HttpClient client, Guid subject, Guid term, int? period, params object[] entries) =>
        client.PutAsJsonAsync(TestApi.Url($"{Api}/score-sheets"), new { groupId = w.GroupA, termId = term, gradeSubjectId = subject, period, entries });

    private Task<HttpResponseMessage> CompleteAsync(HttpClient client) =>
        client.PostAsync(TestApi.Url($"{Education}/academic-years/{w.Year}/complete"), null);

    private static Task<HttpResponseMessage> DeleteTermAsync(HttpClient client, Guid term) =>
        client.DeleteAsync(TestApi.Url($"{Education}/terms/{term}"));

    // ---------------------------------------------------------------- the locks

    private long YearKey => AdvisoryLocks.Key("education.academic_year", w.Year);

    private Task<HttpResponseMessage[]> HoldingTheYearAsync(params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(HoldKey, [("key", YearKey)], requests);

    /// <summary>The table can still be read; the command waits when it saves.</summary>
    private Task<HttpResponseMessage[]> HoldingTheTableAsync(string command, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync($"lock table students.{Tables[command]} in share mode", [], requests);

    /// <summary>The command waits for the year while <paramref name="change"/> is saved.</summary>
    private Task<HttpResponseMessage> ChangedWhileItWaitsAsync(string change, Func<Task<HttpResponseMessage>> send) =>
        Factory.SendWhileAnotherCommitsAsync($"{HoldKey}; {change}", [("key", YearKey), ("jeddah", Jeddah), ("g2", w.G2)], send);

    /// <summary>The students, their enrolments and their scores.</summary>
    private Task<string> RowsAsync() => Factory.ScalarAsync<string>("""
        select string_agg(row, '|' order by row) from (
            select t::text as row from students.students t
            union all select t::text from students.enrolments t
            union all select t::text from students.subject_scores t
            union all select t::text from students.subject_term_levels t) rows
        """);

    private static async Task AssertSavedAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
}
