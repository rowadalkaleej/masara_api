using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>Enrolments and scores that are saved at the same moment as a change of their year or its terms: each is decided on
/// what the one before it saved. So a completed year stays as it was when it was completed, and a term that a student uses
/// stays. Two commands that change the enrolments of one student are decided in turn too, so a student has one running enrolment
/// in a year, and what is saved meanwhile goes along to a new one.</summary>
public sealed class ConcurrentStudentYearTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/students";
    private const string Education = "/api/v1/education";
    private const string HoldKey = "select pg_advisory_xact_lock(@key)";

    /// <summary>What each command saves in, by command.</summary>
    private static readonly Dictionary<string, string> Tables = new()
    {
        ["enrol"] = "enrolments", ["correct"] = "enrolments", ["move"] = "enrolments", ["transfer"] = "enrolments", ["withdraw"] = "enrolments",
        ["save marks"] = "subject_scores", ["save levels"] = "subject_term_levels", ["save year result"] = "year_results",
    };

    /// <summary>The student is withdrawn, and has no guardian any more.</summary>
    private const string LeftWithoutGuardians = "update students.students set \"Status\" = 3; delete from students.student_guardians";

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
    [InlineData("withdraw")]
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

    // ---------------------------------------------------------------- a term gets another type

    [Fact]
    public async Task ATermThatAnEnrolmentStartsIn_KeepsItsType()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> enrol = await PrepareAsync(ahmed, "enrol", w => w.T3);
        await AssertSavedAsync(await enrol());

        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.in_use", MakeT3SupplementaryAsync(ahmed));
    }

    [Fact]
    public async Task ATermWhoseTypeChangesWhileAStudentIsEnrolledInIt_IsInUse()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> enrol = await PrepareAsync(ahmed, "enrol", w => w.T3);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("enrol", enrol, () => MakeT3SupplementaryAsync(ahmed));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.in_use", Task.FromResult(responses[1]));
    }

    [Fact]
    public async Task AStudentEnrolledWhileTheTermGetsAnotherType_IsRefusedForTheTerm()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> enrol = await PrepareAsync(ahmed, "enrol", w => w.T3);
        string before = await RowsAsync();

        HttpResponseMessage[] responses = await HoldingTheYearAsync(() => MakeT3SupplementaryAsync(ahmed), enrol);

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "students.enrolments.term_invalid", Task.FromResult(responses[1]));
        Assert.Equal(before, await RowsAsync());
    }

    // ---------------------------------------------------------------- what else changes while a command waits for the year or the student

    [Theory]
    [InlineData("enrol", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.students.not_found")]
    [InlineData("enrol", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.students.not_found", "student")]
    [InlineData("enrol", "update education.groups set \"Status\" = 2", HttpStatusCode.BadRequest, "students.enrolments.group_invalid")]
    [InlineData("enrol", "update education.groups set \"Status\" = 2", HttpStatusCode.BadRequest, "students.enrolments.group_invalid", "student")]
    [InlineData("enrol", "delete from students.student_guardians", HttpStatusCode.Conflict, "students.guardians.required")]
    [InlineData("enrol", "delete from students.student_guardians", HttpStatusCode.Conflict, "students.guardians.required", "student")]
    [InlineData("move", "delete from students.enrolments", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    [InlineData("move", "update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", HttpStatusCode.Conflict, "students.enrolments.ended")]
    [InlineData("move", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    [InlineData("move", "update education.groups set \"Status\" = 2", HttpStatusCode.BadRequest, "students.enrolments.group_invalid")]
    [InlineData("move", "delete from students.enrolments", HttpStatusCode.NotFound, "students.enrolments.not_found", "student")]
    [InlineData("move", "update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", HttpStatusCode.Conflict, "students.enrolments.ended", "student")]
    [InlineData("move", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.enrolments.not_found", "student")]
    [InlineData("move", "update education.groups set \"Status\" = 2", HttpStatusCode.BadRequest, "students.enrolments.group_invalid", "student")]
    [InlineData("withdraw", "delete from students.enrolments", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    [InlineData("withdraw", "update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", HttpStatusCode.Conflict, "students.enrolments.ended")]
    [InlineData("withdraw", "update students.students set \"BranchId\" = @jeddah", HttpStatusCode.NotFound, "students.enrolments.not_found")]
    public async Task AnEnrolmentIsDecidedOnWhatIsThereAfterTheWait(string command, string change, HttpStatusCode status, string code, string of = "year")
    {
        using HttpClient ahmed = await AhmedAsync();
        // Sara manages Riyadh only: a student who has left it is not there for Sara.
        using HttpClient sara = await SaraAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, command, null, sara);

        await AssertRefusedAsync(status, code, ChangedWhileItWaitsAsync(change, send, of));
    }

    [Theory]
    [InlineData("update students.students set \"BranchId\" = @jeddah", "students.transfer.same_branch")]
    [InlineData("update students.students set \"BranchId\" = @jeddah", "students.transfer.same_branch", "student")]
    [InlineData("update organization.branches set \"IsActive\" = false where \"Id\" = @jeddah", "students.students.branch_invalid")]
    [InlineData("update organization.branches set \"IsActive\" = false where \"Id\" = @jeddah", "students.students.branch_invalid", "student")]
    [InlineData("update education.groups set \"Status\" = 2", "students.enrolments.group_invalid")]
    [InlineData("update education.groups set \"Status\" = 2", "students.enrolments.group_invalid", "student")]
    [InlineData(LeftWithoutGuardians, "students.guardians.required", "year", HttpStatusCode.Conflict)]
    [InlineData(LeftWithoutGuardians, "students.guardians.required", "student", HttpStatusCode.Conflict)]
    public async Task ATransferIsDecidedOnWhatIsThereAfterTheWait(string change, string code, string of = "year", HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, "transfer", null);

        await AssertRefusedAsync(status, code, ChangedWhileItWaitsAsync(change, send, of));
    }

    /// <summary>The transfer starts in the term after.</summary>
    [Theory]
    [InlineData("year")]
    [InlineData("student")]
    public async Task AStudentWithdrawnWhileTheTransferWaits_StaysWithdrawnInTheOldBranch(string of)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, "transfer", w => w.T3);

        await AssertSavedAsync(await ChangedWhileItWaitsAsync("update students.enrolments set \"Status\" = 3, \"EndTermId\" = \"StartTermId\"", send, of));

        Assert.Equal((short)3, await Factory.ScalarAsync<short>("select \"Status\" from students.enrolments where \"Id\" = @id", ("id", enrolment)));
    }

    [Theory]
    [InlineData("year")]
    [InlineData("student")]
    public async Task AnEnrolmentThatRunsOnAfterTheWait_Overlaps(string of)
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareAsync(ahmed, "withdraw", null);
        await AssertSavedAsync(await WithdrawAsync(ahmed, w.T2));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.enrolments.overlap",
            ChangedWhileItWaitsAsync("update students.enrolments set \"EndTermId\" = null", () => EnrolAsync(ahmed, student, w.T3), of));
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

    // ---------------------------------------------------------------- two commands for one student

    [Theory]
    [InlineData("Applicant")]
    [InlineData("Active")]
    public async Task AStudentEnrolledTwiceAtTheSameMoment_IsEnrolledOnce(string status)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> enrol = await PrepareNotEnrolledAsync(ahmed, status);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("enrol", enrol, enrol);

        await AssertAnswersAsync(responses, ["201", "409 students.enrolments.overlap"], running: ["RUH"]);
    }

    [Theory]
    [InlineData("Applicant")]
    [InlineData("Active")]
    public async Task AStudentTransferredWhileTheyAreEnrolled_IsTransferredAfterIt(string status)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> enrol = await PrepareNotEnrolledAsync(ahmed, status);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("enrol", enrol, () => TransferAsync(ahmed, null));

        await AssertAnswersAsync(responses, ["201", "200"], running: ["JED"]);
    }

    /// <summary>The group is one of the old branch, or already one of the new branch.</summary>
    [Theory]
    [InlineData("Applicant", "RUH", "400 students.enrolments.group_invalid")]
    [InlineData("Active", "RUH", "400 students.enrolments.group_invalid")]
    [InlineData("Active", "JED", "409 students.enrolments.overlap")]
    public async Task AStudentEnrolledWhileTheyAreTransferred_IsEnrolledInTheNewBranchOnly(string status, string branch, string refused)
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareNotEnrolledAsync(ahmed, status);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("transfer", () => TransferAsync(ahmed, null),
            () => EnrolAsync(ahmed, student, group: branch == "JED" ? w.GroupJ : w.GroupA));

        await AssertAnswersAsync(responses, ["200", refused], running: ["JED"]);
    }

    [Fact]
    public async Task AStudentTransferredToTwoBranchesAtTheSameMoment_IsInTheLastOne()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> toJeddah = await PrepareAsync(ahmed, "transfer", null);
        Guid group = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/branches/{Dammam}/groups",
            new { academicYearId = w.Year, code = "1D", nameAr = "الأول د", nameEn = "1D", gradeId = w.G1 }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

        HttpResponseMessage[] responses = await HoldingTheTableAsync("transfer", toJeddah, () => TransferAsync(ahmed, null, Dammam, group));

        await AssertAnswersAsync(responses, ["200", "200"], running: ["DMM"]);
    }

    [Fact]
    public async Task AStudentTransferredTwiceToOneBranch_IsAlreadyThere()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> transfer = await PrepareAsync(ahmed, "transfer", null);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("transfer", transfer, transfer);

        await AssertAnswersAsync(responses, ["200", "400 students.transfer.same_branch"], running: ["JED"]);
    }

    /// <summary>Moving, transferring, withdrawing and enrolling wait for each other, so the second one finds what the first one saved.</summary>
    [Theory]
    [InlineData("correct", "correct", "200", "RUH")]
    [InlineData("correct", "move", "200", "RUH")]
    [InlineData("correct", "transfer", "200", "JED")]
    [InlineData("correct", "transfer from T3", "200", "JED")]
    [InlineData("correct", "withdraw", "200", null)]
    [InlineData("correct", "enrol", "409 students.enrolments.overlap", "RUH")]
    [InlineData("move", "move", "409 students.enrolments.ended", "RUH")]
    [InlineData("move", "transfer", "200", "JED")]
    [InlineData("move", "transfer from T3", "200", "JED")]
    [InlineData("move", "withdraw", "409 students.enrolments.ended", "RUH")]
    [InlineData("move", "enrol", "409 students.enrolments.overlap", "RUH")]
    [InlineData("withdraw", "correct", "409 students.enrolments.ended", null)]
    [InlineData("withdraw", "move", "409 students.enrolments.ended", null)]
    [InlineData("withdraw", "transfer", "200", "JED")]
    [InlineData("withdraw", "enrol", "201", "RUH")]
    [InlineData("withdraw", "withdraw", "409 students.enrolments.ended", null)]
    [InlineData("transfer", "correct", "404 students.enrolments.not_found", "JED")]
    [InlineData("transfer", "move", "404 students.enrolments.not_found", "JED")]
    [InlineData("transfer", "withdraw", "404 students.enrolments.not_found", "JED")]
    public async Task ACommandSentWhileAnotherOneChangesTheEnrolment_ComesAfterIt(string first, string second, string answer, string? running)
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareAsync(ahmed, "transfer", null);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.enrolments where \"Id\" = @id for update", [("id", enrolment)], Command(ahmed, first),
            second == "enrol" ? () => EnrolAsync(ahmed, student, w.T3) : Command(ahmed, second));

        await AssertAnswersAsync(responses, ["200", answer], running is null ? [] : [running]);
        Assert.Equal(running is null ? "Withdrawn" : "Active", (await ahmed.GetFromJsonAsync<JsonElement>(TestApi.Url($"{Api}/{student}"))).GetProperty("status").GetString());
    }

    /// <summary>The transfer replaces the enrolment that the save is about, and takes along what is saved on it.</summary>
    [Theory]
    [InlineData("save marks")]
    [InlineData("save levels")]
    [InlineData("save year result")]
    public async Task WhatIsSavedWhileTheStudentIsTransferred_GoesAlong(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareAsync(ahmed, command, null);

        HttpResponseMessage[] responses = await HoldingTheTableAsync(command, save, () => TransferAsync(ahmed, null));

        await AssertAnswersAsync(responses, ["200", "200"], running: ["JED"]);
        Assert.Equal("JED", await SavedInAsync(command));
    }

    [Theory]
    [InlineData("save marks", "400 validation.failed")]
    [InlineData("save levels", "400 validation.failed")]
    [InlineData("save year result", "404 students.enrolments.not_found")]
    public async Task ASaveSentWhileTheStudentIsTransferred_IsRefused(string command, string refused)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareAsync(ahmed, command, null);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("transfer", () => TransferAsync(ahmed, null), save);

        await AssertAnswersAsync(responses, ["200", refused], running: ["JED"]);
        Assert.Equal("", await SavedInAsync(command));
    }

    /// <summary>The student is in 1B since the third term, and somebody still enters the marks of the second one in 1A. The transfer covers the enrolment there as a whole, or
    /// from its second term on.</summary>
    [Theory]
    [InlineData("save marks", false)]
    [InlineData("save marks", true)]
    [InlineData("save levels", false)]
    [InlineData("save levels", true)]
    public async Task WhatIsSavedOnAnEndedEnrolment_WhileTheStudentIsTransferred_GoesAlong(string command, bool inPart)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareEndedAsync(ahmed, command, inPart);

        HttpResponseMessage[] responses = await HoldingTheTableAsync(command, save, () => TransferAsync(ahmed, w.T2));

        await AssertAnswersAsync(responses, ["200", "200"], running: ["JED"]);
        Assert.Equal("JED", await SavedInAsync(command));
    }

    [Theory]
    [InlineData("save marks", false)]
    [InlineData("save marks", true)]
    [InlineData("save levels", false)]
    [InlineData("save levels", true)]
    public async Task ASaveOnAnEndedEnrolment_SentWhileTheStudentIsTransferred_IsRefused(string command, bool inPart)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareEndedAsync(ahmed, command, inPart);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("transfer", () => TransferAsync(ahmed, w.T2), save);

        await AssertAnswersAsync(responses, ["200", "400 validation.failed"], running: ["JED"]);
        Assert.Equal("", await SavedInAsync(command));
    }

    /// <summary>The transfer has read the result that is about to be approved, so the version check refuses it. Sent again, it takes the approval along.</summary>
    [Fact]
    public async Task AYearResultApprovedWhileTheStudentIsTransferred_KeepsItsApproval()
    {
        using HttpClient ahmed = await AhmedAsync();
        HttpResponseMessage saved = await (await PrepareAsync(ahmed, "save year result", null))();
        uint version = (await saved.ReadAsync<JsonElement>()).GetProperty("version").GetUInt32();
        async Task<HttpResponseMessage> ApproveAsync()
        {
            using HttpRequestMessage approve = new(HttpMethod.Post, TestApi.Url($"{Api}/enrolments/{enrolment}/year-result/approve"));
            approve.Headers.IfMatch.Add(new($"\"{version}\""));
            return await ahmed.SendAsync(approve);
        }

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.year_results for update", [], ApproveAsync, () => TransferAsync(ahmed, null));
        await AssertAnswersAsync(responses, ["200", "409 common.concurrency_conflict"], running: ["RUH"]);
        await AssertSavedAsync(await TransferAsync(ahmed, null));

        Assert.Equal("JED", await SavedInAsync("save year result"));
        Assert.Equal((short)3, await Factory.ScalarAsync<short>("select \"Status\" from students.year_results"));
    }

    /// <summary>The branches of the enrolments that the saved rows hang on.</summary>
    private Task<string> SavedInAsync(string command) => Factory.ScalarAsync<string>($"""
        select coalesce(string_agg(b."Code", ', '), '') from students.{Tables[command]} s
        join students.enrolments e on e."Id" = s."EnrolmentId" join organization.branches b on b."Id" = e."BranchId"
        """);

    // ---------------------------------------------------------------- the end and the reopening of the year are handled

    /// <summary>The year is completed, and its enrolments are about to be. A move asks for the year first, so it never meets that change of the enrolment.</summary>
    [Fact]
    public async Task AStudentMovedWhileTheEndOfTheYearIsHandled_StaysWhereTheyAre()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> move = await PrepareAsync(ahmed, "move", null);
        await Factory.ProcessOutboxAsync();
        await AssertSavedAsync(await CompleteAsync(ahmed));

        // The change of the enrolments waits to be saved. The move gets its answer meanwhile.
        HttpResponseMessage? moved = null;
        await Factory.SendInTurnWhileAnotherCommitsAsync("select 1 from students.enrolments for update", [], HandledAsync, async () =>
        {
            moved = await move();
            return await ActivateAsync(ahmed);
        });

        await AssertRefusedAsync(HttpStatusCode.Conflict, "students.enrolments.year_closed", Task.FromResult(moved!));
        Assert.Equal((short)4, await Factory.ScalarAsync<short>("select \"Status\" from students.enrolments"));
    }

    /// <summary>The year is open again, and its completed enrolments are about to run again. Only a transfer changes one of those, so the version check refuses it. Sent again,
    /// it finds what was saved.</summary>
    [Fact]
    public async Task AStudentTransferredWhileTheReopeningOfTheYearIsHandled_IsAConflict()
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> transfer = await PrepareAsync(ahmed, "transfer", null);
        await AssertSavedAsync(await CompleteAsync(ahmed));
        await Factory.ProcessOutboxAsync();
        await AssertSavedAsync(await ActivateAsync(ahmed));

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("select 1 from students.enrolments for update", [], HandledAsync, transfer);

        await AssertAnswersAsync(responses, ["200", "409 common.concurrency_conflict"], running: ["RUH"]);
        await AssertAnswersAsync([await transfer()], ["200"], running: ["JED"]);
    }

    /// <summary>The messages that wait are handled.</summary>
    private async Task<HttpResponseMessage> HandledAsync()
    {
        await Factory.ProcessOutboxAsync();
        return new(HttpStatusCode.OK);
    }

    // ---------------------------------------------------------------- what is saved while a new enrolment in the branch starts

    /// <summary>The third term is entered in 1A, and the student is in 1B from then on.</summary>
    [Theory]
    [InlineData("save marks")]
    [InlineData("save levels")]
    public async Task WhatIsSavedWhileTheStudentIsMoved_GoesAlong(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareAsync(ahmed, command, w => w.T3);

        HttpResponseMessage[] responses = await HoldingTheTableAsync(command, save, () => MoveAsync(ahmed, w.GroupB, w.T3));

        await AssertAnswersAsync(responses, ["200", "200"], running: ["RUH"]);
        Assert.Equal("1B", await SavedInGroupAsync(command));
    }

    /// <summary>A save for a term that the enrolment keeps comes after the move.</summary>
    [Theory]
    [InlineData("save marks", "T3", "400 validation.failed", "")]
    [InlineData("save levels", "T3", "400 validation.failed", "")]
    [InlineData("save marks", "T2", "200", "1A")]
    [InlineData("save levels", "T2", "200", "1A")]
    public async Task ASaveSentWhileTheStudentIsMoved_IsRefused_ForATermThatTheOldEnrolmentDoesNotCoverAnyMore(string command, string term, string answer, string savedIn)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareAsync(ahmed, command, w => term == "T3" ? w.T3 : w.T2);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("move", () => MoveAsync(ahmed, w.GroupB, w.T3), save);

        await AssertAnswersAsync(responses, ["200", answer], running: ["RUH"]);
        Assert.Equal(savedIn, await SavedInGroupAsync(command));
    }

    /// <summary>The save has found the student on the sheet of the third term when they are withdrawn after the second one, and is not done yet when the new enrolment starts.</summary>
    [Theory]
    [InlineData("save marks", "enrol")]
    [InlineData("save levels", "enrol")]
    [InlineData("save marks", "transfer")]
    [InlineData("save levels", "transfer")]
    public async Task WhatIsSavedOnAWithdrawnEnrolment_WhileANewOneStarts_GoesAlong(string command, string start)
    {
        using HttpClient ahmed = await AhmedAsync();
        Func<Task<HttpResponseMessage>> save = await PrepareAsync(ahmed, command, w => w.T3);

        HttpResponseMessage[] responses = await HoldingTheTableAsync(command, save, async () =>
        {
            await AssertSavedAsync(await WithdrawAsync(ahmed, w.T2));
            return start == "enrol" ? await EnrolAsync(ahmed, student, w.T3, w.GroupB) : await TransferAsync(ahmed, w.T3);
        });

        await AssertAnswersAsync(responses, ["200", start == "enrol" ? "201" : "200"], running: [start == "enrol" ? "RUH" : "JED"]);
        Assert.Equal(start == "enrol" ? "1B" : "1J", await SavedInGroupAsync(command));
    }

    /// <summary>The save has read the enrolments of the year, and not yet the marks on them, when the student is moved or enrolled again. It still counts the mark of the third
    /// term, 10 of the 100 of the year, which goes along to the new enrolment.</summary>
    [Theory]
    [InlineData("move")]
    [InlineData("enrol")]
    public async Task AYearResultSavedWhileANewEnrolmentStarts_CountsWhatGoesAlong(string start)
    {
        using HttpClient ahmed = await AhmedAsync();
        await AssertSavedAsync(await (await PrepareAsync(ahmed, "save marks", w => w.T3))());
        if (start == "enrol")
        {
            await AssertSavedAsync(await WithdrawAsync(ahmed, w.T2));
        }

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.general_grades in access exclusive mode", [],
            () => SaveResultAsync(ahmed), () => start == "move" ? MoveAsync(ahmed, w.GroupB, w.T3) : EnrolAsync(ahmed, student, w.T3, w.GroupB));

        await AssertAnswersAsync(responses, ["200", start == "move" ? "200" : "201"], running: ["RUH"]);
        Assert.Equal(10m, (await responses[0].ReadAsync<JsonElement>()).GetProperty("average").GetDecimal());
        Assert.Equal(("1B", "1A"), (await SavedInGroupAsync("save marks"), await SavedInGroupAsync("save year result")));
    }

    /// <summary>The result is of the enrolment that runs now, whichever one the save names.</summary>
    [Fact]
    public async Task AYearResultSentWhileTheStudentIsMoved_IsSavedOnTheNewEnrolment()
    {
        using HttpClient ahmed = await AhmedAsync();
        await PrepareAsync(ahmed, "move", null);

        HttpResponseMessage[] responses = await HoldingTheTableAsync("move", () => MoveAsync(ahmed, w.GroupB, w.T3), () => SaveResultAsync(ahmed));

        await AssertAnswersAsync(responses, ["200", "200"], running: ["RUH"]);
        Assert.Equal("1B", await SavedInGroupAsync("save year result"));
    }

    /// <summary>Both change the mark, so the version check refuses the second one. Sent again, it finds what the first one saved.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMarkSubmittedWhileTheStudentIsMoved_IsNotLost(bool submittedFirst)
    {
        using HttpClient ahmed = await AhmedAsync();
        await AssertSavedAsync(await (await PrepareAsync(ahmed, "save marks", w => w.T3))());
        Task<HttpResponseMessage> SubmitAsync(Guid group) =>
            ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/score-sheets/submit"), new { groupId = group, termId = w.T3, gradeSubjectId = w.G1Math });
        Func<Task<HttpResponseMessage>> submit = () => SubmitAsync(w.GroupA), move = () => MoveAsync(ahmed, w.GroupB, w.T3);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "select 1 from students.subject_scores for update", [], submittedFirst ? [submit, move] : [move, submit]);
        await AssertAnswersAsync(responses, ["200", "409 common.concurrency_conflict"], running: ["RUH"]);
        await AssertSavedAsync(submittedFirst ? await move() : await SubmitAsync(w.GroupB));

        Assert.Equal("1B", await SavedInGroupAsync("save marks"));
        Assert.Equal((short)2, await Factory.ScalarAsync<short>("select \"Status\" from students.subject_scores"));
    }

    private Task<HttpResponseMessage> SaveResultAsync(HttpClient client) =>
        client.PutAsJsonAsync(TestApi.Url($"{Api}/enrolments/{enrolment}/year-result"), new { conductMark = 90 });

    /// <summary>The groups of the enrolments that the saved rows hang on.</summary>
    private Task<string> SavedInGroupAsync(string command) => Factory.ScalarAsync<string>($"""
        select coalesce(string_agg(g."Code", ', '), '') from students.{Tables[command]} s
        join students.enrolments e on e."Id" = s."EnrolmentId" join education.groups g on g."Id" = e."GroupId"
        """);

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
            case "save year result":
                return () => SaveResultAsync(client);
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command, null);
        }
    }

    /// <summary>As <see cref="PrepareAsync"/>, for a student who then moved to 1B from the third term. In 1A since the first term, or only in the second one.</summary>
    private async Task<Func<Task<HttpResponseMessage>>> PrepareEndedAsync(HttpClient ahmed, string command, bool sinceT1)
    {
        Func<Task<HttpResponseMessage>> save = await PrepareAsync(ahmed, command, null);
        if (sinceT1)
        {
            await Factory.ExecuteAsync("update students.enrolments set \"StartTermId\" = @t1", ("t1", w.T1));
        }

        await AssertSavedAsync(await MoveAsync(ahmed, w.GroupB, w.T3));
        return save;
    }

    /// <summary>Makes the school and a student with <paramref name="status"/> and no enrolment, and returns the request that enrols them.</summary>
    private async Task<Func<Task<HttpResponseMessage>>> PrepareNotEnrolledAsync(HttpClient ahmed, string status)
    {
        Func<Task<HttpResponseMessage>> enrol = await PrepareAsync(ahmed, "enrol", null);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Api}/{student}/status", new { status }, HttpStatusCode.OK);
        return enrol;
    }

    /// <summary>A command that changes the running enrolment.</summary>
    private Func<Task<HttpResponseMessage>> Command(HttpClient client, string command) => command switch
    {
        "correct" => () => MoveAsync(client, w.GroupB),
        "move" => () => MoveAsync(client, w.GroupB, w.T3),
        "transfer" => () => TransferAsync(client, null),
        "transfer from T3" => () => TransferAsync(client, w.T3),
        "withdraw" => () => WithdrawAsync(client, w.T2),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
    };

    private async Task<Guid> RegisterAsync(HttpClient client, string idNumber) =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, Riyadh, await StudentFileTests.SaudiAsync(client), idNumber)).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> EnrolAsync(HttpClient client, Guid of, Guid? start = null, Guid? group = null) => client.PostAsJsonAsync(
        TestApi.Url($"{Api}/{of}/enrolments"), new { academicYearId = w.Year, gradeId = w.G1, groupId = group ?? w.GroupA, startTermId = start });

    private Task<HttpResponseMessage> MoveAsync(HttpClient client, Guid group, Guid? from = null) =>
        client.PostAsJsonAsync(TestApi.Url($"{Api}/enrolments/{enrolment}/move"), new { groupId = group, fromTermId = from });

    private Task<HttpResponseMessage> WithdrawAsync(HttpClient client, Guid? last) =>
        client.PostAsJsonAsync(TestApi.Url($"{Api}/enrolments/{enrolment}/withdraw"), new { lastTermId = last });

    private Task<HttpResponseMessage> TransferAsync(HttpClient client, Guid? from, Guid? to = null, Guid? group = null) => client.PostAsJsonAsync(
        TestApi.Url($"{Api}/{student}/transfer"), new { toBranchId = to ?? Jeddah, gradeId = w.G1, groupId = group ?? w.GroupJ, fromTermId = from });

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

    private Task<HttpResponseMessage> ActivateAsync(HttpClient client) =>
        client.PostAsync(TestApi.Url($"{Education}/academic-years/{w.Year}/activate"), null);

    private static Task<HttpResponseMessage> DeleteTermAsync(HttpClient client, Guid term) =>
        client.DeleteAsync(TestApi.Url($"{Education}/terms/{term}"));

    private Task<HttpResponseMessage> MakeT3SupplementaryAsync(HttpClient client) =>
        client.PutAsJsonAsync(TestApi.Url($"{Education}/terms/{w.T3}"), SchoolWorld.TermBody("T3", 70, 200, "Supplementary"));

    // ---------------------------------------------------------------- the locks

    private long YearKey => AdvisoryLocks.Key("education.academic_year", w.Year);

    private long StudentKey => AdvisoryLocks.Key("students.enrolments", student);

    private Task<HttpResponseMessage[]> HoldingTheYearAsync(params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(HoldKey, [("key", YearKey)], requests);

    /// <summary>The table can still be read; the command waits when it saves.</summary>
    private Task<HttpResponseMessage[]> HoldingTheTableAsync(string command, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync($"lock table students.{Tables[command]} in share mode", [], requests);

    /// <summary>The command waits for the year, or for the student, while <paramref name="change"/> is saved.</summary>
    private Task<HttpResponseMessage> ChangedWhileItWaitsAsync(string change, Func<Task<HttpResponseMessage>> send, string of = "year") =>
        Factory.SendWhileAnotherCommitsAsync($"{HoldKey}; {change}", [("key", of == "student" ? StudentKey : YearKey), ("jeddah", Jeddah), ("g2", w.G2)], send);

    /// <summary>The students, their enrolments and their scores.</summary>
    private Task<string> RowsAsync() => Factory.ScalarAsync<string>("""
        select string_agg(row, '|' order by row) from (
            select t::text as row from students.students t
            union all select t::text from students.enrolments t
            union all select t::text from students.subject_scores t
            union all select t::text from students.subject_term_levels t) rows
        """);

    /// <summary>What each request was answered, and the branches of the student's running enrolments.</summary>
    private async Task AssertAnswersAsync(HttpResponseMessage[] responses, string[] answers, string[] running)
    {
        List<string> actual = [];
        foreach (HttpResponseMessage response in responses)
        {
            actual.Add($"{(int)response.StatusCode} {(response.IsSuccessStatusCode ? null : await response.CodeAsync())}".Trim());
        }

        string branches = await Factory.ScalarAsync<string>("""
            select coalesce(string_agg(b."Code", ', ' order by b."Code"), '') from students.enrolments e
            join organization.branches b on b."Id" = e."BranchId" where e."StudentId" = @student and e."Status" = 1
            """, ("student", student));
        string expected = $"{string.Join(" | ", answers)} | running: {string.Join(", ", running)}";
        string found = $"{string.Join(" | ", actual)} | running: {branches}";
        Assert.True(expected == found, $"Expected: {expected}\nActual: {found}");
    }

    private static async Task AssertSavedAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
}
