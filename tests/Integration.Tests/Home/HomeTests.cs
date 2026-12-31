using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Home;

/// <summary>Role dashboards plan A6: each home part shows only what the caller's roles reach. Made-up data.</summary>
public sealed class HomeTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private static readonly string[] OnlyApproves = ["students.results.approve"];

    private static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        HttpResponseMessage response = await client.GetAsync(TestApi.Url(path));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {text}");
        return JsonElement.Parse(text);
    }

    private static Guid[] BranchIds(JsonElement home) =>
        [.. home.GetProperty("branches").EnumerateArray().Select(b => b.GetProperty("branchId").GetGuid())];

    private static JsonElement Branch(JsonElement home, Guid id) =>
        home.GetProperty("branches").EnumerateArray().Single(b => b.GetProperty("branchId").GetGuid() == id);

    [Fact]
    public async Task Home_IsScopedToEachRole()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        // One student in group 1A, which Noura teaches Math, and one in group 1B.
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        Guid first = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1700000001")).GetProperty("id").GetGuid();
        Guid second = (await StudentFileTests.RegisterWithGuardianAsync(sara, Riyadh, saudi, "1700000002", "فهد")).GetProperty("id").GetGuid();
        foreach ((Guid student, Guid group) in new[] { (first, school.GroupA), (second, school.GroupB) })
        {
            await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"/api/v1/students/{student}/enrolments",
                new { academicYearId = school.Year, gradeId = school.G1, groupId = group, programId = school.Program }, HttpStatusCode.Created);
        }

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{Riyadh}/assignments", new
        {
            userId = school.Noura, academicYearId = school.Year, kind = "Subject", gradeSubjectId = school.G1Math, groupId = school.GroupA, role = "Lead",
        }, HttpStatusCode.Created);
        using HttpClient noura = await school.NouraAsync(Factory, Riyadh);

        // Organization administrator: every branch, with approval counts.
        JsonElement org = await GetAsync(ahmed, "/api/v1/students/home");
        Assert.Contains(Riyadh, BranchIds(org));
        Assert.Contains(Jeddah, BranchIds(org));
        Assert.Equal(2, Branch(org, Riyadh).GetProperty("active").GetInt32() + Branch(org, Riyadh).GetProperty("applicants").GetInt32());
        Assert.Equal(0, Branch(org, Riyadh).GetProperty("sheetsToApprove").GetInt32());
        Assert.Contains(org.GetProperty("grades").EnumerateArray(),
            g => g.GetProperty("branchId").GetGuid() == Riyadh && g.GetProperty("gradeId").GetGuid() == school.G1 && g.GetProperty("students").GetInt32() == 2);

        // Branch manager of Riyadh (teacher in Jeddah): Riyadh only.
        JsonElement manager = await GetAsync(sara, "/api/v1/students/home");
        Assert.Equal([Riyadh], BranchIds(manager));

        // Teacher: no branch counts; her taught student and her Math sheet with no marks yet.
        JsonElement teacher = await GetAsync(noura, "/api/v1/students/home");
        Assert.Empty(teacher.GetProperty("branches").EnumerateArray());
        Assert.Empty(teacher.GetProperty("grades").EnumerateArray());
        Assert.Equal(1, teacher.GetProperty("myStudents").GetInt32());
        JsonElement sheet = Assert.Single(teacher.GetProperty("teaching").EnumerateArray());
        Assert.Equal(school.G1Math, sheet.GetProperty("gradeSubjectId").GetGuid());
        Assert.Equal(school.GroupA, sheet.GetProperty("groupId").GetGuid());
        Assert.Equal(1, sheet.GetProperty("students").GetInt32());
        Assert.Equal(0, sheet.GetProperty("entered").GetInt32());

        // Education: groups and teachers per branch for the administrator; the teacher sees groups but no teacher count.
        JsonElement education = await GetAsync(ahmed, "/api/v1/education/home");
        Assert.True(Branch(education, Riyadh).GetProperty("groups").GetInt32() >= 2);
        Assert.Equal(1, Branch(education, Riyadh).GetProperty("teachers").GetInt32());
        JsonElement teacherEducation = await GetAsync(noura, "/api/v1/education/home");
        Assert.Equal([Riyadh], BranchIds(teacherEducation));
        Assert.Equal(JsonValueKind.Null, Branch(teacherEducation, Riyadh).GetProperty("teachers").ValueKind);
    }

    /// <summary>A year result waits from its first save until it is approved, in the branch where the student is in that year.</summary>
    [Fact]
    public async Task YearResultsToApprove_GoUpWithASave_FollowATransfer_AndGoDownWithAnApproval()
    {
        using HttpClient ahmed = await AhmedAsync();
        using HttpClient sara = await SaraAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (Guid student, string result) = await EnrolledAsync(ahmed, school, "1700000001");
        Assert.Equal((0, 0), await WaitingAsync(ahmed));

        JsonElement saved = await SchoolWorld.SendAsync(sara, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        Assert.Equal("Draft", saved.GetProperty("status").GetString());
        Assert.Equal((1, 0), await WaitingAsync(ahmed));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = school.GroupJ, fromTermId = school.T3 }, HttpStatusCode.OK);
        Assert.Equal((0, 1), await WaitingAsync(ahmed));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{result}/approve", null, HttpStatusCode.OK, saved.GetProperty("version").GetUInt32());
        Assert.Equal((0, 0), await WaitingAsync(ahmed));
    }

    [Fact]
    public async Task YearResultsToApprove_AreNotCountedForWhoMayNotApprove()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        (_, string result) = await EnrolledAsync(ahmed, school, "1700000001");
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        using HttpClient specialist = await StaffAsync(ahmed, "specialist", "specialist", Riyadh);
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);

        Assert.Equal(JsonValueKind.Null, Branch(await GetAsync(specialist, "/api/v1/students/home"), Riyadh).GetProperty("yearResultsToApprove").ValueKind);
        JsonElement home = await GetAsync(manager, "/api/v1/students/home");
        Assert.Equal([Jeddah], BranchIds(home));
        Assert.Equal(0, Branch(home, Jeddah).GetProperty("yearResultsToApprove").GetInt32());
    }

    /// <summary>Two results in 1A and one in 1B: the branch has the sum, and the list says where they are. Who approves without the right to see the students
    /// of the branch has none of it on the home page.</summary>
    [Fact]
    public async Task YearResultsWaiting_SayInWhichYearAndGroupTheyAre()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        foreach ((string idNumber, Guid group) in new[] { ("1700000001", school.GroupB), ("1700000002", school.GroupA), ("1700000003", school.GroupA) })
        {
            (_, string result) = await EnrolledAsync(ahmed, school, idNumber, group);
            await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        }

        using HttpClient specialist = await StaffAsync(ahmed, "specialist", "specialist", Riyadh);
        Guid role = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
            new { nameAr = "معتمد", nameEn = "Approver", level = "branch", permissions = OnlyApproves }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await CreateUserAsync(ahmed, "approver", (role, Riyadh));
        using HttpClient approver = await SignInNewUserAsync("approver", Riyadh);

        JsonElement home = await GetAsync(ahmed, "/api/v1/students/home");
        Assert.Equal([(school.Year, "This year", Riyadh, "1A", 2), (school.Year, "This year", Riyadh, "1B", 1)], home.GetProperty("yearResultsWaiting").EnumerateArray().Select(e => (
            e.GetProperty("academicYearId").GetGuid(), e.GetProperty("yearNameEn").GetString()!, e.GetProperty("branchId").GetGuid(),
            e.GetProperty("groupNameEn").GetString()!, e.GetProperty("count").GetInt32())));
        Assert.Equal(3, Branch(home, Riyadh).GetProperty("yearResultsToApprove").GetInt32());
        Assert.Equal(home.GetProperty("yearResultsWaiting").GetRawText(), (await GetAsync(ahmed, "/api/v1/students/results/waiting")).GetRawText());
        Assert.Empty((await GetAsync(specialist, "/api/v1/students/home")).GetProperty("yearResultsWaiting").EnumerateArray());
        Assert.Empty((await GetAsync(approver, "/api/v1/students/home")).GetProperty("yearResultsWaiting").EnumerateArray());
    }

    /// <summary>Submitted marks of a subject that the new grade does not have stay in the results of the student, and no sheet has them.</summary>
    [Fact]
    public async Task SheetsToApprove_AreThoseThatCanBeOpened_AfterAChangeOfGrade()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        Guid enrolment = await SubmittedAsync(ahmed, school, "1700000001", school.T2);
        await SubmittedAsync(ahmed, school, "1700000002", school.T2, school.GroupB);
        Assert.Equal(2, await SheetsAsync(ahmed));

        await MoveAsync(ahmed, enrolment, new { gradeId = school.G2, groupId = school.Group2A, fromTermId = school.T1 });

        Assert.Equal(1, await SheetsAsync(ahmed));
    }

    /// <summary>The sheet of 1A waits for the other student, and that of 1B for who moved there.</summary>
    [Fact]
    public async Task SheetsToApprove_FollowAMoveToAnotherGroup()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        Guid enrolment = await SubmittedAsync(ahmed, school, "1700000001", school.T2);
        await SubmittedAsync(ahmed, school, "1700000002", school.T2);
        Assert.Equal(1, await SheetsAsync(ahmed));

        await MoveAsync(ahmed, enrolment, new { groupId = school.GroupB, fromTermId = school.T2 });
        Assert.Equal(2, await SheetsAsync(ahmed));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/students/score-sheets/approve",
            new { groupId = school.GroupB, termId = school.T2, gradeSubjectId = school.G1Math }, HttpStatusCode.OK);
        Assert.Equal(1, await SheetsAsync(ahmed));
    }

    /// <summary>The mark of the second term stays with the enrolment in 1A, which was withdrawn after the first one.</summary>
    [Fact]
    public async Task SheetsToApprove_LeaveOutATermThatTheEnrolmentDoesNotCoverAnyMore()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        Guid enrolment = await SubmittedAsync(ahmed, school, "1700000001", school.T2);
        await SubmittedAsync(ahmed, school, "1700000002", school.T1);
        Assert.Equal(2, await SheetsAsync(ahmed));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/enrolments/{enrolment}/withdraw", new { lastTermId = school.T1 }, HttpStatusCode.OK);

        Assert.Equal(1, await SheetsAsync(ahmed));
    }

    /// <summary>A level in a subject that only the programme has. The sheet can still be opened, for the other student of the programme, and nothing waits on it.</summary>
    [Fact]
    public async Task SheetsToApprove_LeaveOutASubjectOfAProgrammeThatTheStudentLeft()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/grades/{school.G1}?programId={school.Program}&termId={school.T1}",
            new[] { new { subjectId = school.Science, requirement = "Mandatory" } }, HttpStatusCode.OK);
        Guid science = await Factory.ScalarAsync<Guid>("select \"Id\" from education.grade_subjects where \"ProgramId\" = @program", ("program", school.Program));
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{science}/scale", new { maxMark = 100, passMark = 60, resultLayout = "MasteryLevels" }, HttpStatusCode.OK);
        (_, string result) = await EnrolledAsync(ahmed, school, "1700000001", program: school.Program);
        await EnrolledAsync(ahmed, school, "1700000002", program: school.Program);
        var enrolment = Guid.Parse(result.Split('/')[^2]);
        await SubmitLevelAsync(ahmed, enrolment, school.GroupA, school.T1, science);
        Assert.Equal(1, await SheetsAsync(ahmed));

        await MoveAsync(ahmed, enrolment, new { gradeId = school.G1, groupId = school.GroupA, fromTermId = school.T1 });

        Assert.Single((await GetAsync(ahmed, $"/api/v1/students/score-sheets?groupId={school.GroupA}&termId={school.T1}&gradeSubjectId={science}&period=1"))
            .GetProperty("rows").EnumerateArray());
        Assert.Equal(0, await SheetsAsync(ahmed));
    }

    /// <summary>The mark goes along to a group whose programme has mastery levels, for a subject without a layout of its own. The sheet there shows and approves levels only.</summary>
    [Fact]
    public async Task SheetsToApprove_LeaveOutAMark_WhereTheSheetHasLevels()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        Guid student = await StudentOfAsync(await SubmittedAsync(ahmed, school, "1700000001", school.T2));
        Assert.Equal((1, 0), await SheetsInBothAsync(ahmed));
        Guid group = await LevelsGroupAsync(ahmed, school, Jeddah);

        Guid enrolment = await TransferAsync(ahmed, school, student, group);
        Assert.Equal((0, 0), await SheetsInBothAsync(ahmed));

        await SubmitLevelAsync(ahmed, enrolment, group, school.T2, school.G1Math);
        Assert.Equal((0, 1), await SheetsInBothAsync(ahmed));
    }

    [Fact]
    public async Task SheetsToApprove_LeaveOutALevel_WhereTheSheetHasMarks()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        Guid group = await LevelsGroupAsync(ahmed, school, Riyadh);
        (Guid student, string result) = await EnrolledAsync(ahmed, school, "1700000001", group);
        await SubmitLevelAsync(ahmed, Guid.Parse(result.Split('/')[^2]), group, school.T2, school.G1Math);
        Assert.Equal((1, 0), await SheetsInBothAsync(ahmed));

        Guid enrolment = await TransferAsync(ahmed, school, student, school.GroupJ);
        Assert.Equal((0, 0), await SheetsInBothAsync(ahmed));

        await SubmitMarkAsync(ahmed, enrolment, school.GroupJ, school.T2, school.G1Math);
        Assert.Equal((0, 1), await SheetsInBothAsync(ahmed));
    }

    /// <summary>The layouts are read once for each programme of the groups, so the first two sheets are of a group without one and of a group with one.</summary>
    [Fact]
    public async Task SheetsToApprove_TakeTheSameNumberOfQueries_HoweverManyThereAreInTheSameProgrammes()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld school = await ScaledSchoolAsync(ahmed);
        async Task<(int Sheets, int Queries)> CountedAsync()
        {
            using QueryCounter queries = new();
            int sheets = await SheetsAsync(ahmed);
            return (sheets, queries.Count);
        }

        Guid levels = await LevelsGroupAsync(ahmed, school, Riyadh);
        async Task SubmittedLevelAsync(string idNumber, Guid term)
        {
            (_, string result) = await EnrolledAsync(ahmed, school, idNumber, levels);
            await SubmitLevelAsync(ahmed, Guid.Parse(result.Split('/')[^2]), levels, term, school.G1Math);
        }

        await SubmittedAsync(ahmed, school, "1700000001", school.T1);
        await SubmittedLevelAsync("1700000002", school.T1);
        await SheetsAsync(ahmed);
        (int two, int forTwo) = await CountedAsync();
        await SubmittedAsync(ahmed, school, "1700000003", school.T2);
        await SubmittedAsync(ahmed, school, "1700000004", school.T1, school.GroupB);
        await SubmittedAsync(ahmed, school, "1700000005", school.T3, school.GroupB);
        await SubmittedLevelAsync("1700000006", school.T2);
        (int six, int forSix) = await CountedAsync();

        Assert.Equal((2, 6), (two, six));
        Assert.Equal(forTwo, forSix);
    }

    /// <summary>In 1A or another group in Riyadh since the first term, with the route of their year result.</summary>
    private async Task<(Guid Student, string Result)> EnrolledAsync(HttpClient ahmed, SchoolWorld school, string idNumber, Guid? group = null, Guid? program = null)
    {
        Guid student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber)).GetProperty("id").GetGuid();
        JsonElement enrolment = await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{student}/enrolments",
            new { academicYearId = school.Year, gradeId = school.G1, groupId = group ?? school.GroupA, programId = program, startTermId = school.T1 }, HttpStatusCode.Created);
        return (student, $"/api/v1/students/enrolments/{enrolment.GetProperty("id").GetGuid()}/year-result");
    }

    /// <summary>The school, with a mark in each term for Mathematics of Grade 1.</summary>
    private async Task<SchoolWorld> ScaledSchoolAsync(HttpClient ahmed)
    {
        SchoolWorld school = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"/api/v1/education/grade-subjects/{school.G1Math}/scale", new
        {
            maxMark = 100, passMark = 60,
            components = new[] { (1, 30), (2, 30), (3, 40) }.Select(c => new { termSequence = c.Item1, nameAr = "درجة", nameEn = "Mark", maxMark = c.Item2 }),
        }, HttpStatusCode.OK);
        return school;
    }

    /// <summary>A student of 1A or another group of Grade 1 since the first term, with a submitted mark in Mathematics in that term. Returns the enrolment.</summary>
    private async Task<Guid> SubmittedAsync(HttpClient ahmed, SchoolWorld school, string idNumber, Guid term, Guid? group = null)
    {
        (_, string result) = await EnrolledAsync(ahmed, school, idNumber, group);
        var enrolment = Guid.Parse(result.Split('/')[^2]);
        await SubmitMarkAsync(ahmed, enrolment, group ?? school.GroupA, term, school.G1Math);
        return enrolment;
    }

    private static async Task SubmitMarkAsync(HttpClient client, Guid enrolment, Guid group, Guid term, Guid subject)
    {
        Guid component = (await GetAsync(client, $"/api/v1/students/score-sheets?groupId={group}&termId={term}&gradeSubjectId={subject}"))
            .GetProperty("components")[0].GetProperty("id").GetGuid();
        await SubmitAsync(client, group, term, subject, null, new { enrolmentId = enrolment, componentId = component, mark = 20 });
    }

    private static async Task SubmitLevelAsync(HttpClient client, Guid enrolment, Guid group, Guid term, Guid subject)
    {
        Guid level = (await GetAsync(client, "/api/v1/students/lists/mastery-levels")).EnumerateArray().First().GetProperty("id").GetGuid();
        await SubmitAsync(client, group, term, subject, 1, new { enrolmentId = enrolment, masteryLevelId = level });
    }

    private static async Task SubmitAsync(HttpClient client, Guid groupId, Guid termId, Guid gradeSubjectId, int? period, object entry)
    {
        await SchoolWorld.SendAsync(client, HttpMethod.Put, "/api/v1/students/score-sheets",
            new { groupId, termId, gradeSubjectId, period, entries = new[] { entry } }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(client, HttpMethod.Post, "/api/v1/students/score-sheets/submit", new { groupId, termId, gradeSubjectId, period }, HttpStatusCode.OK);
    }

    /// <summary>A group of Grade 1 in a programme that gives mastery levels.</summary>
    private static async Task<Guid> LevelsGroupAsync(HttpClient ahmed, SchoolWorld school, Guid branch)
    {
        Guid program = (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/education/programs", new
        {
            code = "LEV", nameAr = "الإتقان", nameEn = "Mastery", links = new { grades = new[] { school.G1 } }, attributes = new { resultLayout = "MasteryLevels" },
        }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        return (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/branches/{branch}/groups",
            new { academicYearId = school.Year, code = "1L", nameAr = "الأول إتقان", nameEn = "1L", gradeId = school.G1, programId = program }, HttpStatusCode.Created))
            .GetProperty("id").GetGuid();
    }

    private Task<Guid> StudentOfAsync(Guid enrolment) =>
        Factory.ScalarAsync<Guid>("select \"StudentId\" from students.enrolments where \"Id\" = @id", ("id", enrolment));

    /// <summary>To a group in Jeddah from the first term, so that everything saved goes along. Returns the new enrolment.</summary>
    private async Task<Guid> TransferAsync(HttpClient ahmed, SchoolWorld school, Guid student, Guid group) =>
        (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/students/{student}/transfer",
            new { toBranchId = Jeddah, gradeId = school.G1, groupId = group, fromTermId = school.T1 }, HttpStatusCode.OK)).GetProperty("id").GetGuid();

    private static Task<JsonElement> MoveAsync(HttpClient client, Guid enrolment, object to) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"/api/v1/students/enrolments/{enrolment}/move", to, HttpStatusCode.OK);

    /// <summary>The score sheets to approve in Riyadh.</summary>
    private async Task<int> SheetsAsync(HttpClient client) =>
        Branch(await GetAsync(client, "/api/v1/students/home"), Riyadh).GetProperty("sheetsToApprove").GetInt32();

    /// <summary>The score sheets to approve in Riyadh and in Jeddah.</summary>
    private async Task<(int Riyadh, int Jeddah)> SheetsInBothAsync(HttpClient client)
    {
        JsonElement home = await GetAsync(client, "/api/v1/students/home");
        return (Branch(home, Riyadh).GetProperty("sheetsToApprove").GetInt32(), Branch(home, Jeddah).GetProperty("sheetsToApprove").GetInt32());
    }

    /// <summary>The year results to approve in Riyadh and in Jeddah.</summary>
    private async Task<(int Riyadh, int Jeddah)> WaitingAsync(HttpClient client)
    {
        JsonElement home = await GetAsync(client, "/api/v1/students/home");
        return (Branch(home, Riyadh).GetProperty("yearResultsToApprove").GetInt32(), Branch(home, Jeddah).GetProperty("yearResultsToApprove").GetInt32());
    }
}
