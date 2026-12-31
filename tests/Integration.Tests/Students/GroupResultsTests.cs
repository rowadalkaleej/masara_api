using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>The year results of a group list each student in one group: that of their last enrolment of the year. Sara manages Riyadh. All values are
/// made up.</summary>
public sealed class GroupResultsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";
    private const string Education = "/api/v1/education";

    private HttpClient ahmed = null!;
    private HttpClient sara = null!;
    private SchoolWorld w = null!;

    [Fact]
    public async Task AStudentWhoMovedToAnotherGroup_IsInTheListOfThatGroupAlone()
    {
        (Guid stays, Guid moves) = await TwoInGroupAAsync();
        await MoveAsync(moves, w.GroupB, w.T2);

        Assert.Equal([stays], await ListedAsync(sara, w.GroupA));
        Assert.Equal([moves], await ListedAsync(sara, w.GroupB));
    }

    [Fact]
    public async Task AStudentWhoMovedToAnotherBranch_IsInTheListOfTheGroupThere_WhereTheirResultIsSaved()
    {
        (Guid stays, Guid moves) = await TwoInGroupAAsync();
        await PostAsync($"{moves}/transfer", new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ });
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);

        Assert.Equal([stays], await ListedAsync(sara, w.GroupA));
        Assert.Equal([moves], await ListedAsync(manager, w.GroupJ));
        JsonElement row = Assert.Single((await RowsAsync(manager, w.GroupJ)).EnumerateArray());
        await SchoolWorld.SendAsync(manager, HttpMethod.Put, $"{Students}/enrolments/{row.GetProperty("year").GetProperty("enrolmentId").GetGuid()}/year-result",
            new { conductMark = 100 }, HttpStatusCode.OK);
    }

    [Fact]
    public async Task AStudentWhoCameBack_IsInTheListOnce_AndNotInThatOfTheGroupBetween()
    {
        (Guid stays, Guid returns) = await TwoInGroupAAsync();
        await MoveAsync(returns, w.GroupB, w.T2);
        await MoveAsync(returns, w.GroupA, w.T3);

        Assert.Equal(new[] { stays, returns }.Order(), (await ListedAsync(sara, w.GroupA)).Order());
        Assert.Empty(await ListedAsync(sara, w.GroupB));
    }

    /// <summary>Data from before: a transfer from an earlier term left the enrolment that had ended.</summary>
    [Fact]
    public async Task WhoWasWithdrawn_AndIsTransferredFromAnEarlierTerm_IsInTheListOfTheNewGroupAlone()
    {
        (Guid stays, Guid moves) = await TwoInGroupAAsync(secondFrom: w => w.T2);
        await PostAsync($"enrolments/{await RunningAsync(moves)}/withdraw", new { lastTermId = w.T2 });
        await TransferAsync(moves, w.T1);
        await LeftInGroupAAsync(moves, w.T2);
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);

        Assert.Equal([stays], await ListedAsync(sara, w.GroupA));
        Assert.Equal([moves], await ListedAsync(manager, w.GroupJ));
        JsonElement row = Assert.Single((await RowsAsync(manager, w.GroupJ)).EnumerateArray());
        Guid enrolment = row.GetProperty("year").GetProperty("enrolmentId").GetGuid();
        Assert.Equal(await RunningAsync(moves), enrolment);
        JsonElement saved = await SchoolWorld.SendAsync(manager, HttpMethod.Put, $"{Students}/enrolments/{enrolment}/year-result", new { conductMark = 100 }, HttpStatusCode.OK);
        Assert.Equal(enrolment, saved.GetProperty("enrolmentId").GetGuid());
    }

    [Fact]
    public async Task OfTwoEnrolmentsThatEnded_TheOneMadeLastCounts_WhicheverTermItStartedIn()
    {
        (Guid stays, Guid moves) = await TwoInGroupAAsync(secondFrom: w => w.T2);
        await PostAsync($"enrolments/{await RunningAsync(moves)}/withdraw", new { lastTermId = w.T2 });
        await TransferAsync(moves, w.T1);
        await LeftInGroupAAsync(moves, w.T2);
        await PostAsync($"enrolments/{await RunningAsync(moves)}/withdraw", new { lastTermId = w.T1 });

        Assert.Equal([stays], await ListedAsync(sara, w.GroupA));
        Assert.Equal([moves], await ListedAsync(ahmed, w.GroupJ));
    }

    [Fact]
    public async Task OfTwoEnrolmentsFromTheSameTerm_TheNewestCounts()
    {
        (Guid stays, Guid moves) = await TwoInGroupAAsync();
        await PostAsync($"enrolments/{await RunningAsync(moves)}/withdraw", new { lastTermId = w.T1 });
        await TransferAsync(moves, w.T1);
        await LeftInGroupAAsync(moves, w.T1);
        Assert.Equal(2, (await StatusesAsync(moves)).Length);

        Assert.Equal([stays], await ListedAsync(sara, w.GroupA));
        Assert.Equal([moves], await ListedAsync(ahmed, w.GroupJ));
    }

    [Fact]
    public async Task WhoWasWithdrawnAndWhoseYearIsCompleted_StayInTheList()
    {
        (Guid stays, Guid leaves) = await TwoInGroupAAsync();
        await PostAsync($"enrolments/{await RunningAsync(leaves)}/withdraw", new { lastTermId = w.T2 });
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/education/academic-years/{w.Year}/complete", new { }, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();
        Assert.Equal(["Completed"], await StatusesAsync(stays));
        Assert.Equal(["Withdrawn"], await StatusesAsync(leaves));

        Assert.Equal(new[] { stays, leaves }.Order(), (await ListedAsync(sara, w.GroupA)).Order());
    }

    /// <summary>The year ended in Jeddah, and the student is in Dammam now.</summary>
    [Theory]
    [InlineData("JED")]
    [InlineData("DMM")]
    public async Task TheResultOfLastYear_IsSavedApprovedAndPublished_WhereItEnded_AndWhereTheStudentIsNow(string branch)
    {
        (_, Guid ended) = await EndedInJeddahNowInDammamAsync();
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", await Factory.BranchIdAsync(branch));
        string result = $"{Students}/enrolments/{ended}/year-result";

        JsonElement saved = await SchoolWorld.SendAsync(manager, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        Assert.Equal((90m, "Draft"), (saved.GetProperty("conductMark").GetDecimal(), saved.GetProperty("status").GetString()));
        JsonElement approved = await SchoolWorld.SendAsync(manager, HttpMethod.Post, $"{result}/approve", null, HttpStatusCode.OK, saved.GetProperty("version").GetUInt32());
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        JsonElement published = await SchoolWorld.SendAsync(manager, HttpMethod.Post, $"{result}/publish", null, HttpStatusCode.OK, approved.GetProperty("version").GetUInt32());
        Assert.NotEqual(JsonValueKind.Null, published.GetProperty("publishedAt").ValueKind);
    }

    /// <summary>Its result can still wait for approval, and the home page counts it then.</summary>
    [Fact]
    public async Task TheResultOfAnArchivedYear_IsSavedApprovedAndPublished()
    {
        (_, Guid ended) = await EndedInJeddahNowInDammamAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{w.Year}/archive", new { }, HttpStatusCode.OK);
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);
        string result = $"{Students}/enrolments/{ended}/year-result";

        Assert.Single(await ListedAsync(manager, w.GroupJ));
        JsonElement saved = await SchoolWorld.SendAsync(manager, HttpMethod.Put, result, new { conductMark = 90 }, HttpStatusCode.OK);
        JsonElement approved = await SchoolWorld.SendAsync(manager, HttpMethod.Post, $"{result}/approve", null, HttpStatusCode.OK, saved.GetProperty("version").GetUInt32());
        JsonElement published = await SchoolWorld.SendAsync(manager, HttpMethod.Post, $"{result}/publish", null, HttpStatusCode.OK, approved.GetProperty("version").GetUInt32());
        Assert.NotEqual(JsonValueKind.Null, published.GetProperty("publishedAt").ValueKind);
    }

    /// <summary>The student was in Riyadh until the second term of last year. It has the enrolment from then.</summary>
    [Fact]
    public async Task ABranchThatTheStudentLeftDuringTheYear_ReachesNoResultOfThatYear()
    {
        (Guid first, Guid last) = await EndedInJeddahNowInDammamAsync(firstInRiyadh: true);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/enrolments/{last}/year-result", new { conductMark = 90 }, HttpStatusCode.OK);

        await AssertNotReachedAsync(await SaraAsync(), first, last);
    }

    [Fact]
    public async Task ABranchThatTheStudentWasNeverIn_ReachesNoResult()
    {
        (_, Guid last) = await EndedInJeddahNowInDammamAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/enrolments/{last}/year-result", new { conductMark = 90 }, HttpStatusCode.OK);

        await AssertNotReachedAsync(await SaraAsync(), last);
    }

    [Fact]
    public async Task WhoOnlySeesScoresWhereTheYearEnded_ReadsTheListThere_AndChangesNoResult()
    {
        (_, Guid last) = await EndedInJeddahNowInDammamAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/enrolments/{last}/year-result", new { conductMark = 90 }, HttpStatusCode.OK);
        using HttpClient reader = await StaffWithAsync("reader", Jeddah, "students.scores.view");

        Assert.Single(await ListedAsync(reader, w.GroupJ));
        await AssertNotReachedAsync(reader, last);
    }

    /// <summary>It is in the list of the group there, so the home page counts it there, also when it was saved in the branch of now.</summary>
    [Fact]
    public async Task TheResultOfLastYear_WaitsForApproval_OnTheHomePageOfTheBranchWhereItEnded()
    {
        (_, Guid last) = await EndedInJeddahNowInDammamAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/enrolments/{last}/year-result", new { conductMark = 90 }, HttpStatusCode.OK);

        JsonElement[] branches = [.. (await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"{Students}/home", null, HttpStatusCode.OK)).GetProperty("branches").EnumerateArray()];
        int Waiting(Guid branch) => branches.Single(b => b.GetProperty("branchId").GetGuid() == branch).GetProperty("yearResultsToApprove").GetInt32();
        Assert.Equal((1, 0), (Waiting(Jeddah), Waiting(Dammam)));
    }

    /// <summary>The result of 1B is saved first, and 1A is named first, by its code.</summary>
    [Fact]
    public async Task TheYearResultsThatWait_AreCountedByGroup_UntilTheyAreApproved()
    {
        (Guid first, Guid second) = await TwoInGroupAAsync();
        Guid third = await InGroupAAsync("1950000003", "نورة", w.T1);
        await MoveAsync(third, w.GroupB, w.T1);
        await SaveResultAsync(third);
        await SaveResultAsync(first);
        JsonElement saved = await SaveResultAsync(second);

        Assert.Equal(["This year RUH 1A 2", "This year RUH 1B 1"], await WaitingAsync(sara));
        JsonElement entry = (await SchoolWorld.SendAsync(sara, HttpMethod.Get, $"{Students}/results/waiting", null, HttpStatusCode.OK))[0];
        Assert.Equal((w.Year, "العام الحالي", w.GroupA, "الأول أ"), (entry.GetProperty("academicYearId").GetGuid(), entry.GetProperty("yearNameAr").GetString(),
            entry.GetProperty("groupId").GetGuid(), entry.GetProperty("groupNameAr").GetString()));

        await SchoolWorld.SendAsync(sara, HttpMethod.Post, $"{Students}/enrolments/{await RunningAsync(second)}/year-result/approve", null, HttpStatusCode.OK,
            saved.GetProperty("version").GetUInt32());
        Assert.Equal(["This year RUH 1A 1", "This year RUH 1B 1"], await WaitingAsync(sara));
    }

    /// <summary>Education keeps the years and the groups. One that it does not know any more takes nothing from the others.</summary>
    [Fact]
    public async Task TheYearResultsThatWait_AreCounted_WhenAYearOrAGroupIsNotKnown()
    {
        (Guid first, Guid second) = await TwoInGroupAAsync();
        Guid third = await InGroupAAsync("1950000003", "نورة", w.T1);
        foreach (Guid of in new[] { first, second, third })
        {
            await SaveResultAsync(of);
        }

        await Factory.ExecuteAsync("update students.enrolments set \"GroupId\" = gen_random_uuid() where \"StudentId\" = @id", ("id", second));
        await Factory.ExecuteAsync("""
            update students.enrolments set "AcademicYearId" = @year where "StudentId" = @id;
            update students.year_results set "AcademicYearId" = @year where "StudentId" = @id
            """, ("id", third), ("year", Guid.CreateVersion7()));

        Assert.Equal(["This year RUH — 1", "This year RUH 1A 1", "— RUH 1A 1"], await WaitingAsync(sara));
    }

    /// <summary>One student: last year ended in Jeddah and is archived by now, and this year they are in Dammam.</summary>
    [Fact]
    public async Task TheYearResultsThatWait_AreThoseOfEveryYear_TheNewestFirst_InTheBranchesWhereTheCallerApproves()
    {
        (_, Guid last) = await EndedInJeddahNowInDammamAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Put, $"{Students}/enrolments/{last}/year-result", new { conductMark = 90 }, HttpStatusCode.OK);
        await SaveResultAsync((await RowsAsync(ahmed, w.GroupJ))[0].GetProperty("studentId").GetGuid());
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{w.Year}/archive", new { }, HttpStatusCode.OK);
        using HttpClient jeddah = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);
        using HttpClient reader = await StaffWithAsync("reader", Jeddah, "students.scores.view");

        Assert.Equal(["Next year DMM 2D 1", "This year JED 1J 1"], await WaitingAsync(ahmed));
        Assert.Equal(["This year JED 1J 1"], await WaitingAsync(jeddah));
        Assert.Empty(await WaitingAsync(await SaraAsync()));
        await AssertRefusedAsync(HttpStatusCode.Forbidden, "students.scores.not_allowed", reader.GetAsync(TestApi.Url($"{Students}/results/waiting")));
    }

    /// <summary>Who approves where the year ended has no right to the file of a student who is elsewhere now.</summary>
    [Fact]
    public async Task TheList_SaysWhetherTheReaderMayOpenTheFile()
    {
        await EndedInJeddahNowInDammamAsync();
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);

        Assert.Equal([false], (await FilesAsync(manager, w.GroupJ)).Values);
        Assert.Equal([true], (await FilesAsync(ahmed, w.GroupJ)).Values);
    }

    /// <summary>Such as that the student is suspended in the branch of now.</summary>
    [Fact]
    public async Task TheStatusOfAStudent_IsOnlyForWhoMayOpenTheFile()
    {
        await EndedInJeddahNowInDammamAsync();
        using HttpClient manager = await StaffAsync(ahmed, "manager", "branch_manager", Jeddah);

        Assert.Null(Assert.Single((await RowsAsync(manager, w.GroupJ)).EnumerateArray()).GetProperty("status").GetString());
        Assert.Equal("Active", Assert.Single((await RowsAsync(ahmed, w.GroupJ)).EnumerateArray()).GetProperty("status").GetString());
    }

    /// <summary>As for the file: a teacher opens that of a student in a group they teach now, not of one who was withdrawn from it. However many are listed,
    /// the students they teach are read once.</summary>
    [Fact]
    public async Task ATeacherWhoSeesTheList_MayOpenTheFilesOfTheirOwnStudents()
    {
        (Guid stays, Guid leaves) = await TwoInGroupAAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/branches/{Riyadh}/assignments",
            new { userId = w.Noura, academicYearId = w.Year, kind = "Subject", gradeSubjectId = w.G1Math, groupId = w.GroupA, role = "Lead" }, HttpStatusCode.Created);
        Assert.True((await AssignAsync(ahmed, w.Noura, await RoleAsync("Reads scores", "students.scores.view"), Riyadh)).IsSuccessStatusCode);
        using HttpClient noura = await w.NouraAsync(Factory, Riyadh);
        using QueryCounter queries = new("StudentsDbContext");
        await RowsAsync(noura, w.GroupA);
        int withTwo = queries.Count;

        await PostAsync($"enrolments/{await RunningAsync(leaves)}/withdraw", new { lastTermId = w.T2 });
        Guid third = await InGroupAAsync("1950000003", "نورة", w.T1);
        queries.Reset();
        Dictionary<Guid, bool> files = await FilesAsync(noura, w.GroupA);

        Assert.Equal(withTwo, queries.Count);
        Assert.Equal(new Dictionary<Guid, bool> { [stays] = true, [leaves] = false, [third] = true }, files);
        Assert.Equal(HttpStatusCode.OK, (await noura.GetAsync(TestApi.Url($"{Students}/{stays}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await noura.GetAsync(TestApi.Url($"{Students}/{leaves}"))).StatusCode);
    }

    /// <summary>Whether the reader may open the file, for each student of the list.</summary>
    private static async Task<Dictionary<Guid, bool>> FilesAsync(HttpClient client, Guid group) =>
        (await RowsAsync(client, group)).EnumerateArray().ToDictionary(r => r.GetProperty("studentId").GetGuid(), r => r.GetProperty("canOpenFile").GetBoolean());

    private static async Task AssertNotReachedAsync(HttpClient client, params Guid[] enrolments)
    {
        foreach (string result in enrolments.Select(e => TestApi.Url($"{Students}/enrolments/{e}/year-result").ToString()))
        {
            await AssertRefusedAsync(HttpStatusCode.NotFound, "students.enrolments.not_found", client.PutAsJsonAsync(result, new { conductMark = 10 }));
            await AssertRefusedAsync(HttpStatusCode.NotFound, "students.enrolments.not_found", client.PostAsJsonAsync($"{result}/approve", new { }));
            await AssertRefusedAsync(HttpStatusCode.NotFound, "students.enrolments.not_found", client.PostAsJsonAsync($"{result}/publish", new { }));
        }
    }

    /// <summary>Somebody with a role in the branch that has these permissions alone.</summary>
    private async Task<HttpClient> StaffWithAsync(string name, Guid branch, params string[] permissions)
    {
        await CreateUserAsync(ahmed, name, (await RoleAsync(name, permissions), branch));
        return await SignInNewUserAsync(name, branch);
    }

    /// <summary>A role for one branch.</summary>
    private async Task<Guid> RoleAsync(string name, params string[] permissions) => (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, "/api/v1/identity/roles",
        new { nameAr = name, nameEn = name, level = "branch", permissions }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    /// <summary>In 1A in Riyadh at first, or in 1J from the start; at the end of the year in 1J in Jeddah, and since the next year in Dammam. Returns the first
    /// and the last enrolment of the year that ended.</summary>
    private async Task<(Guid First, Guid Last)> EndedInJeddahNowInDammamAsync(bool firstInRiyadh = false)
    {
        ahmed = await AhmedAsync();
        w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, firstInRiyadh ? Riyadh : Jeddah, await StudentFileTests.SaudiAsync(ahmed), "1950000001", "سالم"))
            .GetProperty("id").GetGuid();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = firstInRiyadh ? w.GroupA : w.GroupJ, startTermId = w.T1 }, HttpStatusCode.Created);
        Guid first = await RunningAsync(student);
        if (firstInRiyadh)
        {
            await TransferAsync(student, w.T2);
        }

        Guid last = await RunningAsync(student);
        (Guid year, Guid term, Guid group) = await NextYearInDammamAsync();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{w.Year}/complete", new { }, HttpStatusCode.OK);
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{year}/activate", new { }, HttpStatusCode.OK);
        await Factory.ProcessOutboxAsync();
        await PostAsync($"{student}/transfer", new { toBranchId = Dammam, gradeId = w.G2, groupId = group, fromTermId = term });
        return (first, last);
    }

    /// <summary>The next year, still planned, with one term and the group 2D of Grade 2 in Dammam.</summary>
    private async Task<(Guid Year, Guid Term, Guid Group)> NextYearInDammamAsync()
    {
        static string D(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        async Task<Guid> CreateAsync(string url, object body) =>
            (await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/{url}", body, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        Guid year = await CreateAsync("academic-years", new { nameAr = "العام القادم", nameEn = "Next year", startDate = D(201), endDate = D(400) });
        JsonElement term = await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Education}/academic-years/{year}/terms",
            new { nameAr = "N1", nameEn = "N1", startDate = D(201), endDate = D(400) }, HttpStatusCode.OK);
        return (year, term.GetProperty("id").GetGuid(), await CreateAsync($"branches/{Dammam}/groups", new { academicYearId = year, code = "2D", nameAr = "الثاني د", nameEn = "2D", gradeId = w.G2 }));
    }

    private async Task<(Guid, Guid)> TwoInGroupAAsync(Func<SchoolWorld, Guid>? secondFrom = null)
    {
        ahmed = await AhmedAsync();
        sara = await SaraAsync();
        w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        return (await InGroupAAsync("1950000001", "سالم", w.T1), await InGroupAAsync("1950000002", "فهد", secondFrom?.Invoke(w) ?? w.T1));
    }

    /// <summary>Enrolled in 1A from that term.</summary>
    private async Task<Guid> InGroupAAsync(string idNumber, string first, Guid from)
    {
        Guid student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), idNumber, first)).GetProperty("id").GetGuid();
        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId = from }, HttpStatusCode.Created);
        return student;
    }

    private async Task MoveAsync(Guid student, Guid group, Guid from) =>
        await PostAsync($"enrolments/{await RunningAsync(student)}/move", new { groupId = group, fromTermId = from });

    /// <summary>An enrolment in 1A that was withdrawn in the term it started in, and was made before the others of the student.</summary>
    private Task LeftInGroupAAsync(Guid student, Guid term) => Factory.ExecuteAsync("""
        insert into students.enrolments select (jsonb_populate_record(e, jsonb_build_object('Id', gen_random_uuid(), 'BranchId', @branch, 'GroupId', @group,
            'StartTermId', @term, 'EndTermId', @term, 'Status', 3, 'CreatedAt', e."CreatedAt" - interval '1 hour'))).* from students.enrolments e where e."StudentId" = @student
        """, ("branch", Riyadh), ("group", w.GroupA), ("term", term), ("student", student));

    /// <summary>To 1J in Jeddah.</summary>
    private async Task TransferAsync(Guid student, Guid from) =>
        await PostAsync($"{student}/transfer", new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ, fromTermId = from });

    private Task<JsonElement> PostAsync(string url, object body) => SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{url}", body, HttpStatusCode.OK);

    private async Task<Guid> RunningAsync(Guid student) =>
        (await EnrolmentsAsync(student)).Single(e => e.GetProperty("status").GetString() == "Enrolled").GetProperty("id").GetGuid();

    private async Task<string[]> StatusesAsync(Guid student) => [.. (await EnrolmentsAsync(student)).Select(e => e.GetProperty("status").GetString()!)];

    private async Task<JsonElement[]> EnrolmentsAsync(Guid student) =>
        [.. (await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"{Students}/{student}/enrolments", null, HttpStatusCode.OK)).EnumerateArray()];

    private async Task<JsonElement> SaveResultAsync(Guid student) => await SchoolWorld.SendAsync(ahmed, HttpMethod.Put,
        $"{Students}/enrolments/{await RunningAsync(student)}/year-result", new { conductMark = 90 }, HttpStatusCode.OK);

    /// <summary>The year results that wait for approval, as "year branch group count".</summary>
    private async Task<string[]> WaitingAsync(HttpClient client)
    {
        Dictionary<Guid, string> branches = new() { [Riyadh] = "RUH", [Jeddah] = "JED", [Dammam] = "DMM" };
        return [.. (await SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/results/waiting", null, HttpStatusCode.OK)).EnumerateArray()
            .Select(e => $"{e.GetProperty("yearNameEn").GetString()} {branches[e.GetProperty("branchId").GetGuid()]} {e.GetProperty("groupNameEn").GetString()} {e.GetProperty("count").GetInt32()}")];
    }

    private static Task<JsonElement> RowsAsync(HttpClient client, Guid group) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/results/groups/{group}", null, HttpStatusCode.OK);

    private static async Task<Guid[]> ListedAsync(HttpClient client, Guid group) =>
        [.. (await RowsAsync(client, group)).EnumerateArray().Select(r => r.GetProperty("studentId").GetGuid())];
}
