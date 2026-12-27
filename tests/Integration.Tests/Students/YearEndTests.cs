using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>What completing an academic year does to its enrolments (masara_docs, issue 235): they end, and the students stay.
/// They are enrolled for the next year without being withdrawn, and their guardians can sign in all the time.</summary>
public sealed class YearEndTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Api = "/api/v1/students";
    private const string Education = "/api/v1/education";

    private HttpClient ahmed = null!;
    private SchoolWorld w = null!;
    private Guid student;

    [Fact]
    public async Task CompletingTheYear_EndsItsEnrolments_AndTheStudentStays()
    {
        Guid enrolment = await PrepareAsync();
        int messages = await MessagesAsync();

        await ChangeYearAsync(w.Year, "complete");

        Assert.Equal("Completed", await EnrolmentStatusAsync(enrolment));
        await AssertStillAStudentAsync();
        Assert.Equal(messages, await MessagesAsync());
    }

    [Fact]
    public async Task ReopeningTheYear_LetsItsEnrolmentsRunAgain_AndNotTheOnesThatEndedBefore()
    {
        Guid first = await PrepareAsync();
        Guid second = (await PostAsync($"{Api}/enrolments/{first}/move", new { groupId = w.GroupB, fromTermId = w.T3 })).GetProperty("id").GetGuid();
        await ChangeYearAsync(w.Year, "complete");
        Assert.Equal(("Moved", "Completed"), (await EnrolmentStatusAsync(first), await EnrolmentStatusAsync(second)));

        await ChangeYearAsync(w.Year, "activate");

        Assert.Equal(("Moved", "Enrolled"), (await EnrolmentStatusAsync(first), await EnrolmentStatusAsync(second)));
    }

    /// <summary>The year is completed and reopened before the first change is handled: what the year is now counts.</summary>
    [Fact]
    public async Task AChangeHandledLate_GoesByWhatTheYearIsNow()
    {
        Guid enrolment = await PrepareAsync();
        await PostAsync($"{Education}/academic-years/{w.Year}/complete", new { });
        await PostAsync($"{Education}/academic-years/{w.Year}/activate", new { });

        await Factory.ProcessOutboxAsync();

        Assert.Equal("Enrolled", await EnrolmentStatusAsync(enrolment));
    }

    [Fact]
    public async Task ForTheNextYear_TheStudentIsEnrolledWithoutBeingWithdrawn()
    {
        Guid old = await PrepareAsync();
        (Guid year, Guid group) = await NextYearAsync();
        await ChangeYearAsync(w.Year, "complete");
        await ChangeYearAsync(year, "activate");

        Guid now = await EnrolAsync(year, group);

        Assert.Equal(("Completed", "Enrolled"), (await EnrolmentStatusAsync(old), await EnrolmentStatusAsync(now)));
        await AssertStillAStudentAsync();
        // Each year's list still shows who was in the grade then.
        Assert.Equal("1A", await GroupsInListAsync(w.Year, w.G1));
        Assert.Equal("2N", await GroupsInListAsync(year, w.G2));
        Assert.Empty(await GroupsInListAsync(year, w.G1));
    }

    /// <summary>The enrolment of the last year is the newer one, because the student moved to 1B after they were enrolled for the next.</summary>
    [Fact]
    public async Task TheRunningEnrolment_SaysTheGrade_AlsoWhenACompletedOneIsNewer()
    {
        Guid thisYear = await PrepareAsync();
        (Guid year, Guid group) = await NextYearAsync();
        await EnrolAsync(year, group);
        await PostAsync($"{Api}/enrolments/{thisYear}/move", new { groupId = w.GroupB, fromTermId = w.T3 });

        await ChangeYearAsync(w.Year, "complete");

        Assert.Equal("Grade 2", await GradeAtTheGuardianAsync());
    }

    [Fact]
    public async Task TheGradeOfTheLastYear_ShowsUntilTheStudentIsWithdrawnFromTheNext()
    {
        await PrepareAsync();
        (Guid year, Guid group) = await NextYearAsync();
        await ChangeYearAsync(w.Year, "complete");
        Assert.Equal("Grade 1", await GradeAtTheGuardianAsync());

        Guid now = await EnrolAsync(year, group);
        await PostAsync($"{Api}/enrolments/{now}/withdraw", new { });

        Assert.Null(await GradeAtTheGuardianAsync());
    }

    /// <summary>Also before the enrolment itself has been completed.</summary>
    [Theory]
    [InlineData(true, "students.enrolments.ended")]
    [InlineData(false, "students.enrolments.year_closed")]
    public async Task InACompletedYear_NobodyIsWithdrawn(bool handled, string code)
    {
        Guid enrolment = await PrepareAsync();
        await PostAsync($"{Education}/academic-years/{w.Year}/complete", new { });
        if (handled)
        {
            await Factory.ProcessOutboxAsync();
        }

        HttpResponseMessage refused = await ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/enrolments/{enrolment}/withdraw"), new { lastTermId = w.T2 });

        Assert.Equal((HttpStatusCode.Conflict, code), (refused.StatusCode, await refused.CodeAsync()));
        await AssertStillAStudentAsync();
    }

    [Fact]
    public async Task AStudentWhoIsEnrolledForTheNextYearToo_StaysUntilTheLastEnrolmentIsWithdrawn()
    {
        Guid thisYear = await PrepareAsync();
        (Guid year, Guid group) = await NextYearAsync();
        Guid nextYear = await EnrolAsync(year, group);
        await Factory.ProcessOutboxAsync();
        int messages = await MessagesAsync();

        await PostAsync($"{Api}/enrolments/{thisYear}/withdraw", new { lastTermId = w.T2 });
        await Factory.ProcessOutboxAsync();
        Assert.Equal(("Withdrawn", "Enrolled"), (await EnrolmentStatusAsync(thisYear), await EnrolmentStatusAsync(nextYear)));
        await AssertStillAStudentAsync();
        Assert.Equal(messages, await MessagesAsync());

        await PostAsync($"{Api}/enrolments/{nextYear}/withdraw", new { });
        JsonElement file = await GetAsync($"{Api}/{student}");
        Assert.Equal("Withdrawn", file.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, file.GetProperty("leftAt").ValueKind);
        Assert.False(await GuardianIsActiveAsync());
    }

    /// <summary>Withdrawing waits until the enrolment for the next year is saved, and then counts it.</summary>
    [Fact]
    public async Task AStudentWithdrawnWhileTheyAreEnrolledForTheNextYear_Stays()
    {
        Guid thisYear = await PrepareAsync();
        (Guid year, Guid group) = await NextYearAsync();

        HttpResponseMessage[] responses = await Factory.SendInTurnWhileAnotherCommitsAsync("lock table students.enrolments in share mode", [],
            () => ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/{student}/enrolments"), new { academicYearId = year, gradeId = w.G2, groupId = group }),
            () => ahmed.PostAsJsonAsync(TestApi.Url($"{Api}/enrolments/{thisYear}/withdraw"), new { lastTermId = w.T2 }));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.OK], responses.Select(r => r.StatusCode));
        Assert.Equal("Withdrawn", await EnrolmentStatusAsync(thisYear));
        await AssertStillAStudentAsync();
    }

    /// <summary>Also while the enrolment of the closed year has not been completed yet.</summary>
    [Fact]
    public async Task AnEnrolmentOfAClosedYear_DoesNotKeepAStudentWhoIsWithdrawn()
    {
        await PrepareAsync();
        (Guid year, Guid group) = await NextYearAsync();
        Guid nextYear = await EnrolAsync(year, group);
        await PostAsync($"{Education}/academic-years/{w.Year}/complete", new { });

        await PostAsync($"{Api}/enrolments/{nextYear}/withdraw", new { });

        Assert.Equal("Withdrawn", (await GetAsync($"{Api}/{student}")).GetProperty("status").GetString());
    }

    /// <summary>Makes the school and a student in 1A with a guardian, and returns the enrolment.</summary>
    private async Task<Guid> PrepareAsync()
    {
        ahmed = await AhmedAsync();
        w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        student = (await StudentFileTests.RegisterWithGuardianAsync(ahmed, Riyadh, await StudentFileTests.SaudiAsync(ahmed), "1600000001")).GetProperty("id").GetGuid();
        Guid enrolment = await EnrolAsync(w.Year, w.GroupA, w.G1);
        await Factory.ProcessOutboxAsync();
        return enrolment;
    }

    /// <summary>The next year, still planned, with one term and the group 2N of Grade 2.</summary>
    private async Task<(Guid Year, Guid Group)> NextYearAsync()
    {
        static string D(int days) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Guid year = (await PostAsync($"{Education}/academic-years",
            new { nameAr = "العام القادم", nameEn = "Next year", startDate = D(201), endDate = D(400) }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await PostAsync($"{Education}/academic-years/{year}/terms", new { nameAr = "N1", nameEn = "N1", startDate = D(201), endDate = D(400) });
        Guid group = (await PostAsync($"{Education}/branches/{Riyadh}/groups",
            new { academicYearId = year, code = "2N", nameAr = "الثاني", nameEn = "2N", gradeId = w.G2 }, HttpStatusCode.Created)).GetProperty("id").GetGuid();
        return (year, group);
    }

    private async Task<Guid> EnrolAsync(Guid year, Guid group, Guid? grade = null) => (await PostAsync($"{Api}/{student}/enrolments",
        new { academicYearId = year, gradeId = grade ?? w.G2, groupId = group }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private async Task ChangeYearAsync(Guid year, string action)
    {
        await PostAsync($"{Education}/academic-years/{year}/{action}", new { });
        await Factory.ProcessOutboxAsync();
    }

    private async Task AssertStillAStudentAsync()
    {
        JsonElement file = await GetAsync($"{Api}/{student}");
        Assert.Equal("Active", file.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, file.GetProperty("leftAt").ValueKind);
        Assert.True(await GuardianIsActiveAsync());
    }

    private async Task<string?> EnrolmentStatusAsync(Guid enrolment) => (await GetAsync($"{Api}/{student}/enrolments")).EnumerateArray()
        .Single(e => e.GetProperty("id").GetGuid() == enrolment).GetProperty("status").GetString();

    private async Task<string> GroupsInListAsync(Guid year, Guid grade) =>
        string.Join(",", (await GetAsync($"{Api}?branchId={Riyadh}&academicYearId={year}&gradeId={grade}")).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("groupNameEn").GetString()));

    /// <summary>The grade beside the student on the page of their guardian.</summary>
    private async Task<string?> GradeAtTheGuardianAsync()
    {
        Guid guardian = (await GetAsync($"{Api}/{student}/parents")).EnumerateArray().Single().GetProperty("userId").GetGuid();
        return (await GetAsync($"{Api}/branches/{Riyadh}/parents/{guardian}")).GetProperty("children").EnumerateArray().Single().GetProperty("gradeNameEn").GetString();
    }

    private Task<bool> GuardianIsActiveAsync() => Factory.ScalarAsync<bool>(
        "select u.\"IsActive\" from identity.users u join students.student_guardians g on g.\"UserId\" = u.\"Id\" where g.\"StudentId\" = @id", ("id", student));

    private async Task<int> MessagesAsync() => (int)await Factory.ScalarAsync<long>("select count(*) from notifications.notifications");

    private Task<JsonElement> GetAsync(string url) => SchoolWorld.SendAsync(ahmed, HttpMethod.Get, url, null, HttpStatusCode.OK);

    private Task<JsonElement> PostAsync(string url, object body, HttpStatusCode expected = HttpStatusCode.OK) =>
        SchoolWorld.SendAsync(ahmed, HttpMethod.Post, url, body, expected);
}
