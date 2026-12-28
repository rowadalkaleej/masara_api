using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>When a student left (masara_docs, ADR 1): the time for which the student's data is kept counts from there.</summary>
public sealed class StudentLeftTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

    [Theory]
    [InlineData("Withdrawn")]
    [InlineData("Transferred")]
    [InlineData("Graduated")]
    public async Task AStatusOfAStudentWhoLeft_RecordsWhen_AndAnotherOneKeepsIt(string status)
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1400000001");
        Assert.Null(await LeftAtAsync(sara, student));
        await SetStatusAsync(sara, student, "Active");
        Assert.Null(await LeftAtAsync(sara, student));

        DateTimeOffset left = Factory.Clock.GetUtcNow();
        await SetStatusAsync(sara, student, status);
        DateTimeOffset? recorded = await LeftAtAsync(sara, student);
        Assert.NotNull(recorded);
        Assert.InRange(recorded.Value, left.AddSeconds(-1), left.AddMinutes(1));

        Factory.Clock.Advance(TimeSpan.FromDays(3));
        foreach (string other in new[] { "Withdrawn", "Transferred", "Graduated" })
        {
            await SetStatusAsync(sara, student, other);
            Assert.Equal(recorded, await LeftAtAsync(sara, student));
        }
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Applicant")]
    public async Task AStudentWhoIsBack_HasNotLeft_AndTheNextTimeCountsAnew(string status)
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1400000002");
        await SetStatusAsync(sara, student, "Withdrawn");
        DateTimeOffset? first = await LeftAtAsync(sara, student);

        await SetStatusAsync(sara, student, status);
        Assert.Null(await LeftAtAsync(sara, student));

        Factory.Clock.Advance(TimeSpan.FromDays(3));
        await SetStatusAsync(sara, student, "Withdrawn");
        Assert.True(await LeftAtAsync(sara, student) >= first!.Value.AddDays(3));
    }

    [Fact]
    public async Task Withdrawing_RecordsWhen_AndATransferToAnotherBranchBringsTheStudentBack()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterAsync(ahmed, "1400000003");
        await WithdrawAsync(ahmed, await EnrolAsync(ahmed, w, student));
        Assert.NotNull(await LeftAtAsync(ahmed, student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer",
            ToJeddah(w), HttpStatusCode.OK);
        Assert.Null(await LeftAtAsync(ahmed, student));
    }

    [Fact]
    public async Task EnrollingAStudentWhoLeft_BringsThemBack_AndTheGuardianSignsInAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterAsync(ahmed, "1400000006");
        await WithdrawAsync(ahmed, await EnrolAsync(ahmed, w, student, w.T1), w.T1);
        Assert.Equal("Withdrawn", await StatusAsync(ahmed, student));
        Assert.False(await GuardianIsActiveAsync(student));

        await EnrolAsync(ahmed, w, student);
        Assert.Equal("Active", await StatusAsync(ahmed, student));
        Assert.Null(await LeftAtAsync(ahmed, student));
        Assert.True(await GuardianIsActiveAsync(student));
    }

    [Fact]
    public async Task EnrollingAStudentWhoLeft_NeedsAGuardian_LikeAnApplicant()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        JsonElement registered = await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(await StudentFileTests.SaudiAsync(ahmed), "1400000007"));
        Guid student = registered.GetProperty("id").GetGuid();
        await SetStatusAsync(ahmed, student, "Withdrawn");

        HttpResponseMessage refused = await ahmed.PostAsJsonAsync(TestApi.Url($"{Students}/{student}/enrolments"),
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA });
        Assert.Equal((HttpStatusCode.Conflict, "students.guardians.required"), (refused.StatusCode, await refused.CodeAsync()));
        Assert.NotNull(await LeftAtAsync(ahmed, student));
    }

    [Fact]
    public async Task TransferringAStudentWhoLeft_BringsThemBack_AndTheGuardianSignsInAgain()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        Guid student = await RegisterAsync(ahmed, "1400000008");
        await WithdrawAsync(ahmed, await EnrolAsync(ahmed, w, student));
        Assert.False(await GuardianIsActiveAsync(student));

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{student}/transfer", ToJeddah(w), HttpStatusCode.OK);
        Assert.Equal("Active", await StatusAsync(ahmed, student));
        Assert.True(await GuardianIsActiveAsync(student));
    }

    [Theory]
    [InlineData("Withdrawn")]
    [InlineData("Applicant")]
    public async Task ATransferThatMakesAStudentActive_NeedsAGuardian(string status)
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        JsonElement registered = await StudentFileTests.RegisterAsync(ahmed, Riyadh, StudentFileTests.Student(await StudentFileTests.SaudiAsync(ahmed), "1400000009"));
        Guid student = registered.GetProperty("id").GetGuid();
        if (status != "Applicant")
        {
            await SetStatusAsync(ahmed, student, status);
        }

        HttpResponseMessage refused = await ahmed.PostAsJsonAsync(TestApi.Url($"{Students}/{student}/transfer"), ToJeddah(w));
        Assert.Equal((HttpStatusCode.Conflict, "students.guardians.required"), (refused.StatusCode, await refused.CodeAsync()));
        JsonElement after = await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"{Students}/{student}", null, HttpStatusCode.OK);
        Assert.Equal((status, Riyadh), (after.GetProperty("status").GetString(), after.GetProperty("branchId").GetGuid()));
    }

    [Fact]
    public async Task AStudentRegisteredAsOneWhoLeft_HasTheDayOfTheEntry()
    {
        using HttpClient sara = await SaraAsync();
        Guid saudi = await StudentFileTests.SaudiAsync(sara);
        JsonElement registered = await SchoolWorld.SendAsync(sara, HttpMethod.Post, Students,
            new { branchId = Riyadh, student = StudentFileTests.Student(saudi, "1400000004"), status = "Graduated" }, HttpStatusCode.Created);
        Assert.NotEqual(JsonValueKind.Null, registered.GetProperty("leftAt").ValueKind);
    }

    /// <summary>Left before the system kept it. The day on which somebody corrects the status is not when the student left.</summary>
    [Fact]
    public async Task WhenItIsNotKnown_AnotherStatusDoesNotGuessIt()
    {
        using HttpClient sara = await SaraAsync();
        Guid student = await RegisterAsync(sara, "1400000005");
        await SetStatusAsync(sara, student, "Withdrawn");
        await Factory.ExecuteAsync("update students.students set \"LeftAt\" = null where \"Id\" = @id", ("id", student));

        await SetStatusAsync(sara, student, "Graduated");
        Assert.Null(await LeftAtAsync(sara, student));
    }

    private object ToJeddah(SchoolWorld w) => new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ };

    private async Task<Guid> RegisterAsync(HttpClient client, string idNumber) =>
        (await StudentFileTests.RegisterWithGuardianAsync(client, Riyadh, await StudentFileTests.SaudiAsync(client), idNumber)).GetProperty("id").GetGuid();

    private static Task SetStatusAsync(HttpClient client, Guid student, string status) =>
        SchoolWorld.SendAsync(client, HttpMethod.Put, $"{Students}/{student}/status", new { status }, HttpStatusCode.OK);

    private static async Task<Guid> EnrolAsync(HttpClient client, SchoolWorld w, Guid student, Guid? startTermId = null) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/{student}/enrolments",
            new { academicYearId = w.Year, gradeId = w.G1, groupId = w.GroupA, startTermId }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static Task WithdrawAsync(HttpClient client, Guid enrolment, Guid? lastTermId = null) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Students}/enrolments/{enrolment}/withdraw", new { lastTermId }, HttpStatusCode.OK);

    private Task<bool> GuardianIsActiveAsync(Guid student) => Factory.ScalarAsync<bool>(
        "select u.\"IsActive\" from identity.users u join students.student_guardians g on g.\"UserId\" = u.\"Id\" where g.\"StudentId\" = @id", ("id", student));

    private static Task<JsonElement> ReadAsync(HttpClient client, Guid student) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/{student}", null, HttpStatusCode.OK);

    private static async Task<string?> StatusAsync(HttpClient client, Guid student) => (await ReadAsync(client, student)).GetProperty("status").GetString();

    private static async Task<DateTimeOffset?> LeftAtAsync(HttpClient client, Guid student)
    {
        JsonElement leftAt = (await ReadAsync(client, student)).GetProperty("leftAt");
        return leftAt.ValueKind == JsonValueKind.Null ? null : leftAt.GetDateTimeOffset();
    }
}
