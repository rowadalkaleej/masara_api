using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.EducationalFoundation;

/// <summary>Teaching assignments and groups that are saved at the same moment as a change of their year or its terms: each is
/// decided on what the one before it saved, so a completed year stays as it was when it was completed.</summary>
public sealed class ConcurrentYearUseTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";
    private const string Conflict = "common.concurrency_conflict";
    private const string HoldKey = "select pg_advisory_xact_lock(@key)";

    /// <summary>Every command that saves an assignment or a group in an open year only.</summary>
    public static TheoryData<string> Commands => new(
        "create an assignment", "change an assignment", "end an assignment", "end an assignment in its first term", "copy assignments",
        "create a group", "reopen a group", "copy groups");

    private string Assignments => $"{Api}/branches/{Riyadh}/assignments";

    private string Groups => $"{Api}/branches/{Riyadh}/groups";

    // ---------------------------------------------------------------- the year is completed

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task ACommandSentWhileItsYearIsCompleted_IsRefused_AndSavesNothing(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (string table, Func<Task<HttpResponseMessage>> send) = await PrepareAsync(ahmed, w, command);
        string before = await RowsAsync(table, w.Year);

        HttpResponseMessage[] responses = await HoldingTheYearAsync(w.Year, () => CompleteAsync(ahmed, w.Year), send);

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict,
            table == "groups" ? "education.groups.year_closed" : "education.teaching.year_closed", Task.FromResult(responses[1]));
        Assert.Equal(before, await RowsAsync(table, w.Year));
    }

    /// <summary>The command has checked the year and is about to save: nobody completes the year in between.</summary>
    [Theory]
    [MemberData(nameof(Commands))]
    public async Task AYearCompletedWhileACommandSaves_IsCompletedAfterIt(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (string table, Func<Task<HttpResponseMessage>> send) = await PrepareAsync(ahmed, w, command);
        string before = await RowsAsync(table, w.Year);

        // This lock lets others read the table, and makes them wait when they save.
        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            $"lock table education.{table} in share mode", [], send, () => CompleteAsync(ahmed, w.Year));

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        Assert.NotEqual(before, await RowsAsync(table, w.Year));
        Assert.Equal("Completed", (await responses[1].ReadAsync<JsonElement>()).GetProperty("status").GetString());
    }

    // ---------------------------------------------------------------- a term is deleted

    [Fact]
    public async Task AnAssignmentAddedWhileItsTermIsDeleted_IsRefusedForTheTerm()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage[] responses = await HoldingTheYearAsync(w.Year,
            () => DeleteTermAsync(ahmed, w.T3), () => AddAsync(ahmed, w, w.G1Math, start: w.T3));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.BadRequest, "education.teaching.term_invalid", Task.FromResult(responses[1]));
    }

    [Fact]
    public async Task ATermDeletedWhileAnAssignmentThatUsesItIsAdded_IsInUse()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "lock table education.teaching_assignments in share mode", [],
            () => AddAsync(ahmed, w, w.G1Math, start: w.T3), () => DeleteTermAsync(ahmed, w.T3));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.in_use", Task.FromResult(responses[1]));
    }

    [Fact]
    public async Task ATermDeletedTwiceAtOnce_IsNotFoundTheSecondTime()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage[] responses = await HoldingTheYearAsync(w.Year, () => DeleteTermAsync(ahmed, w.T3), () => DeleteTermAsync(ahmed, w.T3));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.NotFound, "education.terms.not_found", Task.FromResult(responses[1]));
    }

    // ---------------------------------------------------------------- what the version check refused before the lock

    [Fact]
    public async Task AnAssignmentChangedTwiceAtOnce_FromOneVersion_IsChangedOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        JsonElement assignment = await AssignedAsync(ahmed, w, w.Year);
        uint version = assignment.GetProperty("version").GetUInt32();

        HttpResponseMessage[] responses = await HoldingTheSlotsAsync(w.Year,
            () => ChangeAsync(ahmed, Id(assignment), new { note = "First" }, version),
            () => ChangeAsync(ahmed, Id(assignment), new { note = "Second" }, version));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, Conflict, Task.FromResult(responses[1]));
        Assert.Equal("First", (await AssignmentAsync(ahmed, Id(assignment))).GetProperty("note").GetString());
    }

    [Fact]
    public async Task AnAssignmentChangedTwiceAtOnce_WithoutAVersion_KeepsWhatTheSecondDoesNotSay()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid assignment = Id(await AssignedAsync(ahmed, w, w.Year));

        HttpResponseMessage[] responses = await HoldingTheSlotsAsync(w.Year,
            () => ChangeAsync(ahmed, assignment, new { role = "CoTeacher", note = "First" }),
            () => ChangeAsync(ahmed, assignment, new { note = "Second" }));

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        JsonElement saved = await AssignmentAsync(ahmed, assignment);
        Assert.Equal(("CoTeacher", "Second"), (saved.GetProperty("role").GetString(), saved.GetProperty("note").GetString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAssignmentRemovedWhileItsChangeOrEndWaits_IsNotFound(bool end)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid assignment = Id(await AssignedAsync(ahmed, w, w.Year));

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; delete from education.teaching_assignments where \"Id\" = @id", [("key", YearKey(w.Year)), ("id", assignment)],
            () => end ? EndAsync(ahmed, assignment, w.T3) : ChangeAsync(ahmed, assignment, new { note = "Late" }));

        await AssertRefusedAsync(HttpStatusCode.NotFound, "education.teaching.not_found", Task.FromResult(late));
    }

    [Fact]
    public async Task AnAssignmentEndedWhileItsEndWaits_CannotEndLater()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid assignment = Id(await AssignedAsync(ahmed, w, w.Year));

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; update education.teaching_assignments set \"EndTermId\" = @term where \"Id\" = @id",
            [("key", YearKey(w.Year)), ("id", assignment), ("term", w.T2)], () => EndAsync(ahmed, assignment, w.T3));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "education.teaching.term_invalid", Task.FromResult(late));
        Assert.Equal(w.T2, (await AssignmentAsync(ahmed, assignment)).GetProperty("endTermId").GetGuid());
    }

    [Fact]
    public async Task AGroupClosedWithItsYearWhileItsStatusChanges_StaysClosed()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; update education.groups set \"Status\" = 2 where \"Id\" = @id; update education.academic_years set \"Status\" = 2 where \"Id\" = @year",
            [("key", YearKey(w.Year)), ("id", w.GroupA), ("year", w.Year)], () => StatusAsync(ahmed, w.GroupA, "Active"));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.groups.year_closed", Task.FromResult(late));
    }

    // ---------------------------------------------------------------- what a copy, or a new group, is decided on

    /// <summary>The copy waits for the branch year. What it copies, the group it copies to and the first term are those of the
    /// moment it goes on.</summary>
    [Theory]
    [InlineData("update education.teaching_assignments set \"EndTermId\" = @term where \"AcademicYearId\" = @from", "1A", 0, null)]
    [InlineData("update education.groups set \"Code\" = 'SRC' where \"Id\" = @target", "SRC", 1, null)]
    [InlineData("update education.groups set \"Code\" = '1A' where \"AcademicYearId\" = @from", "SRC", 1, null)]
    [InlineData("update education.academic_terms set \"Kind\" = 1 where \"Id\" = @term", "1A", 1, "T2")]
    public async Task AssignmentsAreCopiedAsTheyAreAfterTheWait(string change, string group, int created, string? firstTerm)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid from = await YearAsync(ahmed);
        Guid source = await GroupAsync(ahmed, from, group, w.G1);
        await AssignedAsync(ahmed, w, from, source);

        HttpResponseMessage copied = await Factory.SendWhileAnotherCommitsAsync($"{HoldKey}; {change}",
            [("key", SlotsKey(w.Year)), ("from", from), ("target", w.GroupA), ("term", w.T1)], () => CopyAssignmentsAsync(ahmed, from, w.Year));

        await AssertSavedAsync(copied);
        Assert.Equal(created, (await copied.ReadAsync<JsonElement>()).GetProperty("created").GetInt32());
        Assert.Equal(firstTerm is null ? 0 : 1, await Factory.ScalarAsync<long>(
            "select count(*) from education.teaching_assignments where \"AcademicYearId\" = @year and \"StartTermId\" = @term",
            ("year", w.Year), ("term", w.T2)));
    }

    [Theory]
    [InlineData("update education.groups set \"Code\" = 'SRC' where \"Id\" = @target", "SRC")]
    [InlineData("update education.groups set \"Code\" = '1A' where \"Id\" = @source", "1A")]
    public async Task AGroupWhoseCodeIsTakenWhileItsCopyWaits_IsSkipped(string change, string code)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid source = await GroupAsync(ahmed, await YearAsync(ahmed), "SRC");

        HttpResponseMessage copied = await Factory.SendWhileAnotherCommitsAsync($"{HoldKey}; {change}",
            [("key", YearKey(w.Year)), ("source", source), ("target", w.GroupA)], () => CopyGroupsAsync(ahmed, w.Year, source));

        await AssertSavedAsync(copied);
        Assert.Equal(code, Assert.Single((await copied.ReadAsync<JsonElement>()).GetProperty("skippedCodes").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task AGroupWhoseCodeIsTakenWhileItWaits_IsRefusedForTheCode()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; update education.groups set \"Code\" = 'NEW' where \"Id\" = @id", [("key", YearKey(w.Year)), ("id", w.GroupA)],
            () => AddGroupAsync(ahmed, w.Year, "NEW"));

        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.groups.code_taken", Task.FromResult(late));
    }

    // ---------------------------------------------------------------- who waits for whom

    [Fact]
    public async Task AssignmentsOfTwoBranches_DoNotWaitForEachOther()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid sara = await Factory.UserIdAsync(ApiFactory.Sara);
        await AssertSavedAsync(await SetAsync(ahmed, "education.teaching.requireSpecialization/global", false));

        // Jeddah gets its answer while the first one of Riyadh has the year and still waits.
        HttpResponseMessage? jeddah = null;
        HttpResponseMessage[] riyadh = await HoldingTheSlotsAsync(w.Year,
            () => AddAsync(ahmed, w, w.G1Math),
            async () =>
            {
                jeddah = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/branches/{Jeddah}/assignments"),
                    new { userId = sara, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, role = "Lead" });
                Assert.Equal(1, await Factory.WaitingRequestsAsync());
                return await AddAsync(ahmed, w, w.G1Science);
            });

        await AssertSavedAsync(jeddah!);
        await AssertSavedAsync(riyadh[0]);
        await AssertSavedAsync(riyadh[1]);
    }

    /// <summary>All commands take the year first and the lead checks second. With another order in one of them, two could wait
    /// for each other.</summary>
    [Theory]
    [InlineData("create an assignment")]
    [InlineData("change an assignment")]
    [InlineData("copy assignments")]
    public async Task ACommandThatWaitsForItsYear_DoesNotHoldTheLeadChecks(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (_, Func<Task<HttpResponseMessage>> send) = await PrepareAsync(ahmed, w, command);

        // The second request is sent once the first one waits for the year.
        bool free = false;
        await HoldingTheYearAsync(w.Year, send, async () =>
        {
            free = await Factory.ScalarAsync<bool>("select pg_try_advisory_xact_lock(@key)", ("key", SlotsKey(w.Year)));
            return await CompleteAsync(ahmed, w.Year);
        });

        Assert.True(free);
    }

    // ---------------------------------------------------------------- the requests

    /// <summary>Makes what the command needs, and returns the table it saves in and the request.</summary>
    private async Task<(string Table, Func<Task<HttpResponseMessage>> Send)> PrepareAsync(HttpClient client, SchoolWorld w, string command)
    {
        switch (command)
        {
            case "create an assignment":
                return ("teaching_assignments", () => AddAsync(client, w, w.G1Math));
            case "change an assignment":
                Guid changed = Id(await AssignedAsync(client, w, w.Year));
                return ("teaching_assignments", () => ChangeAsync(client, changed, new { note = "Changed" }));
            case "end an assignment":
                Guid ended = Id(await AssignedAsync(client, w, w.Year));
                return ("teaching_assignments", () => EndAsync(client, ended, w.T3));
            case "end an assignment in its first term":
                Guid removed = Id(await AssignedAsync(client, w, w.Year));
                return ("teaching_assignments", () => EndAsync(client, removed, w.T2));
            case "copy assignments":
                Guid from = await YearAsync(client);
                await AssignedAsync(client, w, from);
                return ("teaching_assignments", () => CopyAssignmentsAsync(client, from, w.Year));
            case "create a group":
                return ("groups", () => AddGroupAsync(client, w.Year, "NEW"));
            case "reopen a group":
                await AssertSavedAsync(await StatusAsync(client, w.GroupA, "Closed"));
                return ("groups", () => StatusAsync(client, w.GroupA, "Active"));
            case "copy groups":
                Guid source = await GroupAsync(client, await YearAsync(client), "SRC");
                return ("groups", () => CopyGroupsAsync(client, w.Year, source));
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command, null);
        }
    }

    private Task<HttpResponseMessage> AddAsync(HttpClient client, SchoolWorld w, Guid gradeSubject, Guid? start = null) =>
        AddAsync(client, w, w.Year, gradeSubject, null, start);

    private Task<HttpResponseMessage> AddAsync(HttpClient client, SchoolWorld w, Guid year, Guid gradeSubject, Guid? group, Guid? start) =>
        client.PostAsJsonAsync(TestApi.Url(Assignments), new
        {
            userId = w.Noura, academicYearId = year, kind = "Subject", gradeSubjectId = gradeSubject, groupId = group, role = "Lead", startTermId = start,
        });

    /// <summary>Noura leads Math of Grade 1: from the current term, T2, in the year of <paramref name="w"/>.</summary>
    private async Task<JsonElement> AssignedAsync(HttpClient client, SchoolWorld w, Guid year, Guid? group = null)
    {
        HttpResponseMessage response = await AddAsync(client, w, year, w.G1Math, group, null);
        await AssertSavedAsync(response);
        return (await response.ReadAsync<JsonElement>()).GetProperty("assignment");
    }

    private async Task<HttpResponseMessage> ChangeAsync(HttpClient client, Guid assignment, object body, uint? version = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Assignments}/{assignment}")) { Content = JsonContent.Create(body) };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await client.SendAsync(request);
    }

    private Task<HttpResponseMessage> EndAsync(HttpClient client, Guid assignment, Guid term) =>
        client.PostAsJsonAsync(TestApi.Url($"{Assignments}/{assignment}/end"), new { termId = term });

    private Task<HttpResponseMessage> CopyAssignmentsAsync(HttpClient client, Guid from, Guid to) =>
        client.PostAsJsonAsync(TestApi.Url($"{Assignments}/copy"), new { fromAcademicYearId = from, toAcademicYearId = to });

    private async Task<JsonElement> AssignmentAsync(HttpClient client, Guid id) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Get, Assignments, null, HttpStatusCode.OK)).EnumerateArray().Single(a => Id(a) == id);

    private Task<HttpResponseMessage> AddGroupAsync(HttpClient client, Guid year, string code, Guid? grade = null) =>
        client.PostAsJsonAsync(TestApi.Url(Groups), new { academicYearId = year, code, nameAr = code, nameEn = code, gradeId = grade });

    private async Task<Guid> GroupAsync(HttpClient client, Guid year, string code, Guid? grade = null)
    {
        HttpResponseMessage response = await AddGroupAsync(client, year, code, grade);
        await AssertSavedAsync(response);
        return Id(await response.ReadAsync<JsonElement>());
    }

    private Task<HttpResponseMessage> StatusAsync(HttpClient client, Guid group, string status) =>
        client.PostAsJsonAsync(TestApi.Url($"{Groups}/{group}/status"), new { status });

    private Task<HttpResponseMessage> CopyGroupsAsync(HttpClient client, Guid to, params Guid[] groups) =>
        client.PostAsJsonAsync(TestApi.Url($"{Groups}/copy"), new { targetAcademicYearId = to, groupIds = groups });

    /// <summary>Another year, planned and without terms.</summary>
    private static async Task<Guid> YearAsync(HttpClient client) => Id(await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Api}/academic-years",
        new { nameAr = "Other", nameEn = "Other", startDate = "2030-09-01", endDate = "2031-06-20" }, HttpStatusCode.Created));

    private static Task<HttpResponseMessage> CompleteAsync(HttpClient client, Guid year) =>
        client.PostAsync(TestApi.Url($"{Api}/academic-years/{year}/complete"), null);

    private static Task<HttpResponseMessage> DeleteTermAsync(HttpClient client, Guid term) => client.DeleteAsync(TestApi.Url($"{Api}/terms/{term}"));

    // ---------------------------------------------------------------- the locks

    private static long YearKey(Guid year) => AdvisoryLocks.Key("education.academic_year", year);

    /// <summary>The lock of the lead checks in Riyadh.</summary>
    private long SlotsKey(Guid year) => AdvisoryLocks.Key("education.assignments", Riyadh, year);

    private Task<HttpResponseMessage[]> HoldingTheYearAsync(Guid year, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(HoldKey, [("key", YearKey(year))], requests);

    private Task<HttpResponseMessage[]> HoldingTheSlotsAsync(Guid year, params Func<Task<HttpResponseMessage>>[] requests) =>
        Factory.SendInTurnWhileAnotherCommitsAsync(HoldKey, [("key", SlotsKey(year))], requests);

    private Task<string> RowsAsync(string table, Guid year) => Factory.ScalarAsync<string>(
        $"select coalesce(string_agg(t::text, '|' order by \"Id\"), '') from education.{table} t where \"AcademicYearId\" = @year", ("year", year));

    private static async Task AssertSavedAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

    private static Guid Id(JsonElement of) => of.GetProperty("id").GetGuid();
}
