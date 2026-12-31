using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.Erasure;

/// <summary>Marks, levels and year results that are saved, and enrolments that are changed, at the same moment as the erasure of their student. The one waits for the other: what was saved first is erased
/// too, and what comes second finds nobody. All values are made up.</summary>
public sealed class ErasureDuringASaveTests(ApiFactory factory) : ErasureRequestTestBase(factory)
{
    private const string Sheets = Students + "/score-sheets";

    private HttpClient ahmed = null!;
    private SchoolWorld w = null!;
    private Guid student;
    private Guid enrolment;
    private Guid[] components = [];
    private Guid[] levels = [];

    /// <summary>What each save writes, by save. The first one of its kind, or a change of what is there.</summary>
    private static readonly Dictionary<string, string> Tables = new()
    {
        ["first mark"] = "subject_scores", ["changed mark"] = "subject_scores", ["first level"] = "subject_term_levels", ["changed level"] = "subject_term_levels",
        ["first year result"] = "year_results", ["changed year result"] = "year_results", ["submitted marks"] = "subject_scores",
    };

    [Theory]
    [InlineData("first mark")]
    [InlineData("changed mark")]
    [InlineData("first level")]
    [InlineData("changed level")]
    [InlineData("first year result")]
    [InlineData("changed year result")]
    [InlineData("submitted marks")]
    [InlineData("approved year result")]
    public async Task AStudentErasedDuringASave_IsErasedWithWhatWasSaved(string save)
    {
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(save);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync(
            save == "approved year result" ? "select 1 from students.year_results for update" : $"lock table students.{Tables[save]} in share mode", [], send, EraseAsync);

        Assert.Equal("200 | 200", await AnswersAsync(responses));
        await AssertNothingIsLeftAsync();
    }

    /// <summary>The erasure has deleted the marks, the levels and the year results, and is about to delete the enrolments.</summary>
    [Theory]
    [InlineData("first mark", "400 validation.failed")]
    [InlineData("changed mark", "400 validation.failed")]
    [InlineData("first level", "400 validation.failed")]
    [InlineData("changed level", "400 validation.failed")]
    [InlineData("first year result", "404 students.enrolments.not_found")]
    [InlineData("changed year result", "404 students.enrolments.not_found")]
    [InlineData("submitted marks", "200")]
    [InlineData("approved year result", "409 common.concurrency_conflict")]
    public async Task ASaveDuringAnErasure_FindsNobody(string save, string answer)
    {
        Func<Task<HttpResponseMessage>> send = await PrepareAsync(save);

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.enrolments in share mode", [], EraseAsync, send);

        Assert.Equal($"200 | {answer}", await AnswersAsync(responses));
        if (save == "submitted marks")
        {
            Assert.Empty((await responses[1].ReadAsync<JsonElement>()).GetProperty("rows").EnumerateArray());
        }

        await AssertNothingIsLeftAsync();
    }

    /// <summary>The first mark stands behind the second one in the table, so the erasure comes to it last. Whoever submits or saves the sheet goes the other way round.</summary>
    [Theory]
    [InlineData("submitted marks")]
    [InlineData("changed marks")]
    public async Task ASheetWithTwoMarksOfTheStudent_AndTheErasure_DoNotWaitForEachOther(string save)
    {
        await PrepareAsync("changed mark");
        await OkAsync(SaveMarksAsync(10, 20));
        await OkAsync(SaveMarksAsync(11));
        foreach (Guid term in new[] { w.T1, w.T2 })
        {
            // Another key of an index puts the row behind the other one, as a change does once its page is full.
            await Factory.ExecuteAsync("update students.subject_scores set \"TermId\" = @term where \"Mark\" = 11", ("term", term));
        }


        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("select 1 from students.subject_scores where \"Mark\" = 11 for update", [],
            save == "changed marks" ? () => SaveMarksAsync(12, 21) : SubmitAsync, EraseAsync);

        Assert.Equal("200 | 200", await AnswersAsync(responses));
        await AssertNothingIsLeftAsync();
    }

    /// <summary>The erasure has the row of the student, and has not come to the enrolments yet.</summary>
    [Theory]
    [InlineData("corrected")]
    [InlineData("moved")]
    public async Task AnEnrolmentChangedDuringAnErasure_IsNotFound(string change)
    {
        await PrepareAsync("changed mark");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.subject_scores in share mode", [],
            EraseAsync, () => MoveAsync(change == "moved" ? w.T2 : w.T1));

        Assert.Equal("200 | 404 students.enrolments.not_found", await AnswersAsync(responses));
        await AssertNothingIsLeftAsync();
    }

    [Theory]
    [InlineData("corrected")]
    [InlineData("moved")]
    public async Task AStudentErasedWhileTheirEnrolmentIsChanged_IsErasedWithIt(string change)
    {
        await PrepareAsync("changed mark");

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.enrolments in share mode", [],
            () => MoveAsync(change == "moved" ? w.T2 : w.T1), EraseAsync);

        Assert.Equal("200 | 200", await AnswersAsync(responses));
        await AssertNothingIsLeftAsync();
    }

    /// <summary>Withdrawn after the first term, with a mark of the second one that goes along to the new enrolment. Whoever is enrolled again is not erased.</summary>
    [Theory]
    [InlineData("enrolled", "201")]
    [InlineData("transferred", "200")]
    public async Task AnErasureWhileTheStudentComesBack_IsRefused(string comes, string answer)
    {
        await PrepareLeftAsync();

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.subject_scores in share mode", [], ComeBack(comes), EraseAsync);

        Assert.Equal($"{answer} | 409 students.erasure.student_active", await AnswersAsync(responses));
        Assert.Equal(1, await CountAsync("students.subject_scores s join students.enrolments e on e.\"Id\" = s.\"EnrolmentId\" where e.\"Status\" = 1 and s.\"Mark\" = 10"));
    }

    /// <summary>The guardians went with the rest, so there is none to come back with.</summary>
    [Theory]
    [InlineData("enrolled")]
    [InlineData("transferred")]
    public async Task AStudentWhoComesBackDuringTheirErasure_IsRefused(string comes)
    {
        await PrepareLeftAsync();

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.subject_scores in share mode", [], EraseAsync, ComeBack(comes));

        Assert.Equal("200 | 409 students.guardians.required", await AnswersAsync(responses));
        await AssertNothingIsLeftAsync();
    }

    private async Task PrepareLeftAsync()
    {
        await PrepareAsync("changed mark");
        await OkAsync(PostAsync(ahmed, $"{Students}/enrolments/{enrolment}/withdraw", new { lastTermId = w.T1 }));
        await LeftAgoAsync(student, "5 years 2 days");
    }

    /// <summary>From the second term on.</summary>
    private Func<Task<HttpResponseMessage>> ComeBack(string comes) => comes == "enrolled"
        ? () => PostAsync(ahmed, $"{Students}/{student}/enrolments", new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupB, startTermId = w.T2 })
        : () => PostAsync(ahmed, $"{Students}/{student}/transfer", new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ, fromTermId = w.T2 });

    /// <summary>A student of 1A who left more than five years ago by their file, with what the save needs, and the request that saves.</summary>
    private async Task<Func<Task<HttpResponseMessage>>> PrepareAsync(string save)
    {
        ahmed = await AhmedAsync();
        w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Math}/scale", new
        {
            maxMark = 100, passMark = 60,
            components = new[] { (1, 30), (2, 30), (2, 40) }.Select(c => new { termSequence = c.Item1, nameAr = "درجة", nameEn = "Mark", maxMark = c.Item2 }),
        }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{w.G1Science}/scale",
            new { maxMark = 100, passMark = 60, resultLayout = "MasteryLevels" }, HttpStatusCode.OK);
        levels = [.. (await GetAsync(ahmed, $"{Students}/lists/mastery-levels")).EnumerateArray().Select(l => l.GetProperty("id").GetGuid())];
        student = await RegisterAsync(ahmed, "1720000001");
        enrolment = await EnrolAsync(ahmed, w, student);
        components = [.. (await GetAsync(ahmed, $"{Sheets}?groupId={w.GroupA}&termId={w.T2}&gradeSubjectId={w.G1Math}")).GetProperty("components").EnumerateArray()
            .Select(c => c.GetProperty("id").GetGuid())];
        await SetStatusAsync(ahmed, student, "Withdrawn");
        await LeftAgoAsync(student, "5 years 2 days");

        switch (save)
        {
            case "first mark":
                return () => SaveMarksAsync(10);
            case "changed mark":
                await OkAsync(SaveMarksAsync(10));
                return () => SaveMarksAsync(11);
            case "first level":
                return () => SaveLevelAsync(levels[0]);
            case "changed level":
                await OkAsync(SaveLevelAsync(levels[0]));
                return () => SaveLevelAsync(levels[1]);
            case "first year result":
                return () => SaveResultAsync(90, null);
            case "changed year result":
                uint seen = (await OkAsync(SaveResultAsync(90, null))).GetProperty("version").GetUInt32();
                return () => SaveResultAsync(91, seen);
            case "submitted marks":
                await OkAsync(SaveMarksAsync(10));
                return SubmitAsync;
            case "approved year result":
                uint saved = (await OkAsync(SaveResultAsync(90, null))).GetProperty("version").GetUInt32();
                return () => ResultAsync(HttpMethod.Post, "/approve", null, saved);
            default:
                throw new ArgumentOutOfRangeException(nameof(save), save, null);
        }
    }

    /// <summary>To 1B. In the term in which the enrolment starts that is a correction.</summary>
    private Task<HttpResponseMessage> MoveAsync(Guid from) => PostAsync(ahmed, $"{Students}/enrolments/{enrolment}/move", new { groupId = w.GroupB, fromTermId = from });

    private Task<HttpResponseMessage> EraseAsync() => EraseEndedAsync(ahmed, student, Rest);

    /// <summary>The marks of the second term, in the order of its components.</summary>
    private Task<HttpResponseMessage> SaveMarksAsync(params int[] marks) => ahmed.PutAsJsonAsync(TestApi.Url(Sheets), new
    {
        groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math,
        entries = marks.Select((mark, i) => new { enrolmentId = enrolment, componentId = components[i], mark }),
    });

    private Task<HttpResponseMessage> SaveLevelAsync(Guid level) => ahmed.PutAsJsonAsync(TestApi.Url(Sheets), new
    {
        groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Science, period = 1, entries = new[] { new { enrolmentId = enrolment, masteryLevelId = level } },
    });

    private Task<HttpResponseMessage> SubmitAsync() =>
        PostAsync(ahmed, $"{Sheets}/submit", new { groupId = w.GroupA, termId = w.T2, gradeSubjectId = w.G1Math });

    private Task<HttpResponseMessage> SaveResultAsync(int conductMark, uint? version) => ResultAsync(HttpMethod.Put, "", new { conductMark }, version);

    private async Task<HttpResponseMessage> ResultAsync(HttpMethod method, string step, object? body, uint? version)
    {
        using HttpRequestMessage request = new(method, TestApi.Url($"{Students}/enrolments/{enrolment}/year-result{step}")) { Content = body is null ? null : JsonContent.Create(body) };
        if (version is not null)
        {
            request.Headers.IfMatch.Add(new($"\"{version}\""));
        }

        return await ahmed.SendAsync(request);
    }

    private static async Task<string> AnswersAsync(HttpResponseMessage[] responses)
    {
        List<string> answers = [];
        foreach (HttpResponseMessage response in responses)
        {
            answers.Add($"{(int)response.StatusCode} {(response.IsSuccessStatusCode ? null : await response.CodeAsync())}".Trim());
        }

        return string.Join(" | ", answers);
    }

    /// <summary>No row, and no entry of the audit log that says what was in one.</summary>
    private async Task AssertNothingIsLeftAsync()
    {
        foreach (string table in new[] { "enrolments", "subject_scores", "subject_term_levels", "year_results" })
        {
            Assert.Equal(0, await CountAsync($"students.{table}"));
        }

        Assert.Equal(1, await CountAsync("students.erasures where \"StudentId\" = @id", ("id", student)));
        Assert.Equal(0, await CountAsync("shared.audit_logs where entity_name in ('SubjectScore', 'SubjectTermLevel', 'YearResult', 'Enrolment') and (entity_id is not null or new_values is not null)"));
    }
}
