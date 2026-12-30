using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;

namespace Integration.Tests.Students;

/// <summary>The year results of a group list each student in one group: that of their last enrolment of the year. Sara manages Riyadh. All values are
/// made up.</summary>
public sealed class GroupResultsTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Students = "/api/v1/students";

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

    /// <summary>A transfer can start in any term of the year, also before that of an enrolment which has ended.</summary>
    [Fact]
    public async Task WhoWasWithdrawn_AndIsTransferredFromAnEarlierTerm_IsInTheListOfTheNewGroupAlone()
    {
        (Guid stays, Guid moves) = await TwoInGroupAAsync(secondFrom: w => w.T2);
        await PostAsync($"enrolments/{await RunningAsync(moves)}/withdraw", new { lastTermId = w.T2 });
        await TransferAsync(moves, w.T1);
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

    /// <summary>To 1J in Jeddah.</summary>
    private async Task TransferAsync(Guid student, Guid from) =>
        await PostAsync($"{student}/transfer", new { toBranchId = Jeddah, gradeId = w.G1, groupId = w.GroupJ, fromTermId = from });

    private Task<JsonElement> PostAsync(string url, object body) => SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"{Students}/{url}", body, HttpStatusCode.OK);

    private async Task<Guid> RunningAsync(Guid student) =>
        (await EnrolmentsAsync(student)).Single(e => e.GetProperty("status").GetString() == "Enrolled").GetProperty("id").GetGuid();

    private async Task<string[]> StatusesAsync(Guid student) => [.. (await EnrolmentsAsync(student)).Select(e => e.GetProperty("status").GetString()!)];

    private async Task<JsonElement[]> EnrolmentsAsync(Guid student) =>
        [.. (await SchoolWorld.SendAsync(ahmed, HttpMethod.Get, $"{Students}/{student}/enrolments", null, HttpStatusCode.OK)).EnumerateArray()];

    private static Task<JsonElement> RowsAsync(HttpClient client, Guid group) =>
        SchoolWorld.SendAsync(client, HttpMethod.Get, $"{Students}/results/groups/{group}", null, HttpStatusCode.OK);

    private static async Task<Guid[]> ListedAsync(HttpClient client, Guid group) =>
        [.. (await RowsAsync(client, group)).EnumerateArray().Select(r => r.GetProperty("studentId").GetGuid())];
}
