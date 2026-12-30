using System.Net;
using System.Text.Json;
using Integration.Tests.Students;

namespace Integration.Tests.EducationalFoundation;

/// <summary>The history of one group, for who may view the group and holds <c>audit.view</c>, both in the branch of the group.</summary>
public sealed class GroupHistoryTests(ApiFactory factory) : RecordHistoryTestBase(factory)
{
    private const string Education = "/api/v1/education";

    [Fact]
    public async Task WhoeverReadsTheWholeLog_FindsTheSameRowsHere()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SetStatusAsync(ahmed, w.GroupA, "Active");

        JsonElement history = await ReadAsync(ahmed, History(w.GroupA));

        Assert.Equal(["Update", "Create"], Actions(history));
        Assert.Equal("1A", Rows(history)[1].GetProperty("newValues").GetProperty("Code").GetString());
        Assert.Equal((await ReadAsync(ahmed, $"/api/v1/audit?entity=Group&entityId={w.GroupA}")).GetRawText(), history.GetRawText());
    }

    /// <summary>Sara manages Riyadh and teaches in Jeddah. The branch she works in says nothing about the group.</summary>
    [Fact]
    public async Task TheManagerOfTheBranch_ReadsIt_WhicheverBranchTheyWorkIn()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        using HttpClient sara = await SaraAsync();

        foreach (Guid? branch in new Guid?[] { Riyadh, Jeddah, null })
        {
            sara.WorkIn(branch);
            Assert.Equal(["Create"], Actions(await ReadAsync(sara, History(w.GroupA))));
        }
    }

    [Fact]
    public async Task WhoeverMayNotReadIt_GetsTheAnswerForAGroupThatIsNotThere()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await GuardianBranchesTests.ChildOfNewGuardianAsync(ahmed, Riyadh);

        await AssertItTakesBothPermissionsInItsBranchAsync(
            ahmed, "education.groups.view", $"{Education}/branches/{Jeddah}/groups/{w.GroupA}", History, w.GroupA);
    }

    [Fact]
    public async Task TheHeadSupervisor_ReadsIt_WhileTheBranchIsActive()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);

        await AssertTheHeadSupervisorReadsItWhileTheBranchIsActiveAsync(ahmed, "Group", "education", History, w.GroupA);
    }

    [Fact]
    public async Task ItComesInPages_WithTheRowsOfTheGroupAlone()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        await SetStatusAsync(ahmed, w.GroupA, "Active");
        await SetStatusAsync(ahmed, w.GroupB, "Active");
        await SetStatusAsync(ahmed, w.GroupA, "Closed");

        JsonElement first = await ReadAsync(ahmed, $"{History(w.GroupA)}?page=1&pageSize=2");
        JsonElement second = await ReadAsync(ahmed, $"{History(w.GroupA)}?page=2&pageSize=2");

        Assert.Equal(((1, 2, 3), (2, 2, 3)), (Paging(first), Paging(second)));
        Assert.Equal(["Update", "Update"], Actions(first));
        Assert.Equal(["Create"], Actions(second));
        Assert.All([.. Rows(first), .. Rows(second)], r => Assert.Equal(w.GroupA.ToString(), r.GetProperty("entityId").GetString()));
    }

    /// <summary>The same rule as for a student.</summary>
    [Fact]
    public async Task WhoMadeAChange_IsToldOfAnAccountThatTheReaderCanOpen_AndOfWhoWorksInTheBranchNow()
    {
        using HttpClient ahmed = await AhmedAsync();
        SchoolWorld w = await SchoolWorld.CreateAsync(ahmed, Riyadh, Jeddah);
        using HttpClient sara = await SaraAsync();
        await SetStatusAsync(sara, w.GroupA, "Active");
        await ChangeByAJobAsync("Group", "education", w.GroupA);

        Assert.Equal(["nobody", ApiFactory.Sara, "hidden"], await MadeByAsync(sara, History(w.GroupA)));
        Assert.Equal(["nobody", ApiFactory.Sara, ApiFactory.Ahmed], await MadeByAsync(ahmed, History(w.GroupA)));
        // Who may not list users.
        using HttpClient supervisor = await StaffAsync(ahmed, "supervisor", "branch_special_education_supervisor", Riyadh);
        Assert.Equal(["nobody", ApiFactory.Sara, "hidden"], await MadeByAsync(supervisor, History(w.GroupA)));
        await TakeRolesAsync(await Factory.UserIdAsync(ApiFactory.Sara));
        Assert.Equal(["nobody", "hidden", "hidden"], await MadeByAsync(supervisor, History(w.GroupA)));
    }

    private Task SetStatusAsync(HttpClient client, Guid group, string status) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"{Education}/branches/{Riyadh}/groups/{group}/status", new { status }, HttpStatusCode.OK);

    private static string History(Guid group) => $"{Education}/groups/{group}/history";
}
