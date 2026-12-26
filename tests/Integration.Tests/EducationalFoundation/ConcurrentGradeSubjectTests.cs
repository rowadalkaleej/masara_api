using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Persistence;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.EducationalFoundation;

/// <summary>The grade-subject matrix that is saved at the same moment as a change of its term, of an assignment or of the matrix
/// itself: each is decided on what the one before it saved, and is told the real reason when it is refused.</summary>
public sealed class ConcurrentGradeSubjectTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/education";
    private const string TermInvalid = "education.grade_subjects.term_invalid";
    private const string Conflict = "common.concurrency_conflict";
    private const string HoldKey = "select pg_advisory_xact_lock(@key)";

    /// <summary>These locks let others read the tables, and make them wait when they save.</summary>
    private const string HoldMatrix = "lock table education.grade_subjects, education.grade_subject_periods in share mode";
    private const string HoldMatrixAndAssignments = "lock table education.grade_subject_periods, education.teaching_assignments in share mode";

    /// <summary>Both ways to edit the matrix, from a chosen term and from the default term.</summary>
    public static TheoryData<bool, bool> Edits => new() { { false, true }, { false, false }, { true, true }, { true, false } };

    private string Assignments => $"{Api}/branches/{Riyadh}/assignments";

    // ---------------------------------------------------------------- the term

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task AMatrixSavedWhileItsTermIsDeleted_IsRefusedForTheTerm_AndSavesNothing(bool bySubject, bool chosen)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        string before = await MatrixAsync();

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; delete from education.academic_terms where \"Id\" = @term",
            [("key", YearKey(w.Year)), ("term", chosen ? w.T3 : w.T2)], () => SaveAsync(ahmed, w, bySubject, chosen ? w.T3 : null, "Elective"));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, TermInvalid, Task.FromResult(late));
        Assert.Equal(before, await MatrixAsync());
    }

    /// <summary>The matrix has saved its periods and is about to commit: nobody deletes the term in between.</summary>
    [Theory]
    [MemberData(nameof(Edits))]
    public async Task ATermDeletedWhileAMatrixThatUsesItIsSaved_IsInUse(bool bySubject, bool chosen)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid term = chosen ? w.T3 : w.T2;

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            "lock table shared.audit_logs in share mode", [],
            () => SaveAsync(ahmed, w, bySubject, chosen ? term : null, "Elective"), () => ahmed.DeleteAsync(TestApi.Url($"{Api}/terms/{term}")));

        await AssertSavedAsync(responses[0]);
        await AssertRefusedAsync(HttpStatusCode.Conflict, "education.terms.in_use", Task.FromResult(responses[1]));
        Assert.Equal("Elective", await RequirementAsync(ahmed, w.G1, w.Math, term));
    }

    [Theory]
    [InlineData("update education.academic_terms set \"Kind\" = 1 where \"Id\" = @term")]
    [InlineData("update education.academic_years set \"Status\" = 3 where \"Id\" = (select \"AcademicYearId\" from education.academic_terms where \"Id\" = @term)")]
    public async Task AMatrixWhoseTermCanNoLongerBeChosen_IsRefusedForTheTerm(string change)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; {change}", [("key", YearKey(w.Year)), ("term", w.T3)], () => SaveAsync(ahmed, w, false, w.T3, "Elective"));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, TermInvalid, Task.FromResult(late));
    }

    [Fact]
    public async Task AGradeDeactivatedWhileTheMatrixWaits_GetsNoNewRequirement()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage late = await Factory.SendWhileAnotherCommitsAsync(
            $"{HoldKey}; update education.grades set \"Status\" = 1 where \"Id\" = @grade", [("key", YearKey(w.Year)), ("grade", w.G1)],
            () => SaveAsync(ahmed, w, false, w.T3, "Elective"));

        await AssertRefusedAsync(HttpStatusCode.BadRequest, "education.grade_subjects.invalid", Task.FromResult(late));
    }

    // ---------------------------------------------------------------- the assignments of a removed subject

    /// <summary>The subject is removed first. An assignment for it that waited is decided on that.</summary>
    [Theory]
    [InlineData("create", HttpStatusCode.Conflict, "education.teaching.not_in_term")]
    [InlineData("copy", HttpStatusCode.OK, null)]
    [InlineData("change", HttpStatusCode.Conflict, "education.teaching.not_in_term")]
    [InlineData("change a version", HttpStatusCode.Conflict, Conflict)]
    [InlineData("end", HttpStatusCode.BadRequest, "education.teaching.term_invalid")]
    public async Task AnAssignmentSavedWhileItsSubjectIsRemoved_DoesNotOutliveIt(string command, HttpStatusCode status, string? code)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, w, command);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldMatrixAndAssignments, [], () => SaveAsync(ahmed, w, false, w.T3, null), send);

        await AssertSavedAsync(responses[0]);
        Assert.Equal(0, await LeftInT3Async(w));
        Assert.Equal((status, code), (responses[1].StatusCode, await responses[1].CodeAsync()));
    }

    /// <summary>The assignment is saved first. The removal ends it with the others.</summary>
    [Theory]
    [InlineData("create")]
    [InlineData("copy")]
    [InlineData("change")]
    [InlineData("end")]
    public async Task ASubjectRemovedWhileAnAssignmentForItIsSaved_EndsIt(string command)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(ahmed, w, command);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            HoldMatrixAndAssignments, [], send, () => SaveAsync(ahmed, w, false, w.T3, null));

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        Assert.Equal(0, await LeftInT3Async(w));
        Assert.Equal(1, await Factory.ScalarAsync<long>(
            "select count(*) from education.teaching_assignments where \"AcademicYearId\" = @year and \"EndTermId\" = @term", ("year", w.Year), ("term", w.T3)));
    }

    // ---------------------------------------------------------------- the matrix twice

    [Fact]
    public async Task TwoSavesOfOneCell_AreBothSaved_AndTheLastOneCounts()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(HoldMatrix, [],
            () => SaveAsync(ahmed, w, false, w.T3, null), () => SaveAsync(ahmed, w, true, w.T3, "Elective"));

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        Assert.Equal("Elective", await RequirementAsync(ahmed, w.G1, w.Math, w.T3));
        Assert.Equal("Mandatory", await RequirementAsync(ahmed, w.G1, w.Math, w.T2));
        Assert.Equal(2, await PeriodsAsync(w.G1Math));
    }

    [Fact]
    public async Task ASubjectAddedToAGradeTwiceAtOnce_IsAddedOnce()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Task<HttpResponseMessage> Add() => PutAsync(ahmed, $"grades/{w.G2}", w.T3, new { subjectId = w.Science, requirement = "Mandatory" });

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(HoldMatrix, [], Add, Add);

        await AssertSavedAsync(responses[0]);
        await AssertSavedAsync(responses[1]);
        Assert.Equal("Mandatory", await RequirementAsync(ahmed, w.G2, w.Science, w.T3));
        Assert.Equal(1, await PeriodsAsync(Id((await responses[1].ReadAsync<JsonElement>()).EnumerateArray()
            .Single(i => i.GetProperty("subjectId").GetGuid() == w.Science))));
    }

    // ---------------------------------------------------------------- the requests

    /// <summary>Makes what the command needs, and returns the request. All are about Noura, who teaches Math in Grade 1.</summary>
    private async Task<Func<Task<HttpResponseMessage>>> PrepareAsync(HttpClient client, SchoolWorld w, string command)
    {
        if (command == "create")
        {
            return () => AssignAsync(client, w, w.Year);
        }

        if (command == "copy")
        {
            Guid from = Id(await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Api}/academic-years",
                new { nameAr = "Other", nameEn = "Other", startDate = "2030-09-01", endDate = "2031-06-20" }, HttpStatusCode.Created));
            await AssertSavedAsync(await AssignAsync(client, w, from));
            return () => client.PostAsJsonAsync(TestApi.Url($"{Assignments}/copy"), new { fromAcademicYearId = from, toAcademicYearId = w.Year });
        }

        HttpResponseMessage response = await AssignAsync(client, w, w.Year);
        await AssertSavedAsync(response);
        JsonElement assignment = (await response.ReadAsync<JsonElement>()).GetProperty("assignment");
        return command switch
        {
            "change" => () => ChangeAsync(client, Id(assignment), null),
            "change a version" => () => ChangeAsync(client, Id(assignment), assignment.GetProperty("version").GetUInt32()),
            "end" => () => client.PostAsJsonAsync(TestApi.Url($"{Assignments}/{Id(assignment)}/end"), new { termId = w.T3 }),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
        };
    }

    private Task<HttpResponseMessage> AssignAsync(HttpClient client, SchoolWorld w, Guid year) => client.PostAsJsonAsync(TestApi.Url(Assignments),
        new { userId = w.Noura, academicYearId = year, kind = "Subject", gradeSubjectId = w.G1Math, role = "Lead" });

    /// <summary>Changes the note. The assignment runs to the end of the year.</summary>
    private async Task<HttpResponseMessage> ChangeAsync(HttpClient client, Guid assignment, uint? version)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, TestApi.Url($"{Assignments}/{assignment}"))
        {
            Content = JsonContent.Create(new { role = "Lead", note = "Changed", endTermId = (Guid?)null }),
        };
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await client.SendAsync(request);
    }

    /// <summary>Math of Grade 1 from <paramref name="term"/> onwards; null is the default term.</summary>
    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, SchoolWorld w, bool bySubject, Guid? term, string? requirement) => bySubject
        ? PutAsync(client, $"subjects/{w.Math}", term, new { gradeId = w.G1, requirement })
        : PutAsync(client, $"grades/{w.G1}", term, new { subjectId = w.Math, requirement });

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string edited, Guid? term, object cell) =>
        client.PutAsJsonAsync(TestApi.Url($"{Api}/grade-subjects/{edited}{(term is { } t ? $"?termId={t}" : "")}"), new[] { cell });

    // ---------------------------------------------------------------- what is saved

    /// <summary>The requirement of the subject in the term; null when it does not apply there.</summary>
    private static async Task<string?> RequirementAsync(HttpClient client, Guid grade, Guid subject, Guid term) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Api}/grade-subjects?gradeId={grade}&subjectId={subject}&termId={term}", null, HttpStatusCode.OK))
            .EnumerateArray().Where(i => i.GetProperty("isActive").GetBoolean()).Select(i => i.GetProperty("requirement").GetString()).SingleOrDefault();

    private Task<string> MatrixAsync() => Factory.ScalarAsync<string>(
        """
        select (select string_agg(g::text, '|' order by "Id") from education.grade_subjects g)
            || (select string_agg(p::text, '|' order by "Id") from education.grade_subject_periods p)
        """);

    private Task<long> PeriodsAsync(Guid gradeSubject) => Factory.ScalarAsync<long>(
        "select count(*) from education.grade_subject_periods where \"GradeSubjectId\" = @id", ("id", gradeSubject));

    /// <summary>The assignments for Math in Grade 1 that run in T3, the last term of the year.</summary>
    private Task<long> LeftInT3Async(SchoolWorld w) => Factory.ScalarAsync<long>(
        "select count(*) from education.teaching_assignments where \"GradeSubjectId\" = @id and \"AcademicYearId\" = @year and \"EndTermId\" is null",
        ("id", w.G1Math), ("year", w.Year));

    private static long YearKey(Guid year) => AdvisoryLocks.Key("education.academic_year", year);

    private static async Task AssertSavedAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

    private static Guid Id(JsonElement of) => of.GetProperty("id").GetGuid();
}
