using System.Net;
using System.Text.Json;
using Integration.Tests.Acceptance;
using Integration.Tests.Students;

namespace Integration.Tests.Organization;

/// <summary>What an administrator has to fix before special education can work, in the overview: the active branches without a Supervisor, and
/// whether there is a Head Supervisor. The demo user Hessa is the one Supervisor there is at first, in Riyadh.</summary>
public sealed class SupervisionOverviewTests(ApiFactory factory) : AcceptanceBase(factory)
{
    private const string Supervisor = "branch_special_education_supervisor";
    private const string HeadSupervisor = "special_education_supervisor";
    private const string Overview = "/api/v1/organization/overview";

    private static async Task<JsonElement> SupervisionAsync(HttpClient client) =>
        (await SchoolWorld.SendAsync(client, HttpMethod.Get, Overview, null, HttpStatusCode.OK)).GetProperty("supervision");

    private static Task<HashSet<Guid>> WithoutSupervisorAsync(HttpClient client) => BranchesAsync(client, "branchIdsWithoutSupervisor");

    private static Task<HashSet<Guid>> WithWaitingAppointmentAsync(HttpClient client) => BranchesAsync(client, "branchIdsWithWaitingAppointment");

    private static async Task<HashSet<Guid>> BranchesAsync(HttpClient client, string list) =>
        [.. (await SupervisionAsync(client)).GetProperty(list).EnumerateArray().Select(b => b.GetGuid())];

    private static async Task<bool> HasHeadAsync(HttpClient client) => (await SupervisionAsync(client)).GetProperty("hasHeadSupervisor").GetBoolean();

    private static Task DeactivateUserAsync(HttpClient client, Guid user) =>
        SchoolWorld.SendAsync(client, HttpMethod.Post, $"/api/v1/identity/users/{user}/deactivate", null, HttpStatusCode.NoContent);

    [Fact]
    public async Task AnActiveBranch_IsListed_UntilASupervisorIsAppointedToIt()
    {
        using HttpClient ahmed = await AhmedAsync();
        Assert.Equal(["branchIdsWithoutSupervisor", "branchIdsWithWaitingAppointment", "hasHeadSupervisor"], (await SupervisionAsync(ahmed)).EnumerateObject().Select(p => p.Name).Order());

        // No branch has a special education student.
        Assert.Equal([Jeddah, Dammam], await WithoutSupervisorAsync(ahmed));

        Guid reem = await CreateUserAsync(ahmed, "reem", Supervisor, Jeddah);
        Assert.Equal([Dammam], await WithoutSupervisorAsync(ahmed));

        // Someone who cannot sign in any more supervises nothing.
        await DeactivateUserAsync(ahmed, reem);
        Assert.Equal([Jeddah, Dammam], await WithoutSupervisorAsync(ahmed));
    }

    [Fact]
    public async Task ABranchWhereAnAppointmentWaits_IsNamed_AndStillHasNoSupervisor()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamed = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Assert.Empty(await WithWaitingAppointmentAsync(ahmed));

        Assert.Equal(HttpStatusCode.Created, (await AppointAsync(ahmed, mohamed, await Factory.RoleIdAsync(Supervisor), Jeddah)).StatusCode);
        Assert.Equal([Jeddah], await WithWaitingAppointmentAsync(ahmed));
        Assert.Equal([Jeddah, Dammam], await WithoutSupervisorAsync(ahmed));

        await Factory.ApproveWaitingAsync(mohamed);
        Assert.Empty(await WithWaitingAppointmentAsync(ahmed));
        Assert.Equal([Dammam], await WithoutSupervisorAsync(ahmed));
    }

    [Fact]
    public async Task ADeactivatedBranch_IsNotListed()
    {
        using HttpClient ahmed = await AhmedAsync();
        await AppointAsync(ahmed, await Factory.UserIdAsync(ApiFactory.Mohamed), await Factory.RoleIdAsync(Supervisor), Dammam);

        await SchoolWorld.SendAsync(ahmed, HttpMethod.Post, $"/api/v1/organization/branches/{Dammam}/deactivate", null, HttpStatusCode.OK);

        Assert.Equal([Jeddah], await WithoutSupervisorAsync(ahmed));
        Assert.Empty(await WithWaitingAppointmentAsync(ahmed));
    }

    [Fact]
    public async Task WhetherThereIsAHeadSupervisor_FollowsTheAppointment_AndTheirBranchesStillNeedASupervisor()
    {
        using HttpClient ahmed = await AhmedAsync();
        Assert.False(await HasHeadAsync(ahmed));

        Guid layla = await CreateUserAsync(ahmed, "layla", HeadSupervisor);
        Assert.True(await HasHeadAsync(ahmed));
        Assert.Equal([Jeddah, Dammam], await WithoutSupervisorAsync(ahmed));

        await DeactivateUserAsync(ahmed, layla);
        Assert.False(await HasHeadAsync(ahmed));
    }

    [Fact]
    public async Task ThePlatformAdministrator_SeesTheSame_AndMayAppointBoth()
    {
        using HttpClient admin = await AdminAsync();
        Assert.False(await HasHeadAsync(admin));
        Assert.Equal([Jeddah, Dammam], await WithoutSupervisorAsync(admin));

        await CreateUserAsync(admin, "layla", HeadSupervisor);
        await CreateUserAsync(admin, "reem", Supervisor, Jeddah, Dammam);

        Assert.True(await HasHeadAsync(admin));
        Assert.Empty(await WithoutSupervisorAsync(admin));
    }

    [Fact]
    public async Task NobodyElseIsTold_TheHeadSupervisorIncluded()
    {
        using HttpClient ahmed = await AhmedAsync();

        // The Head Supervisor opens the overview, without this part.
        using HttpClient layla = await StaffAsync(ahmed, "layla", HeadSupervisor);
        Assert.Equal(JsonValueKind.Null, (await SupervisionAsync(layla)).ValueKind);

        using HttpClient sara = await SaraAsync();
        using HttpClient nora = await StaffAsync(ahmed, "nora", "academic_coordinator", Riyadh);
        using HttpClient huda = await StaffAsync(ahmed, "huda", Supervisor, Riyadh);
        foreach (HttpClient client in new[] { sara, nora, huda })
        {
            await AssertRefusedAsync(HttpStatusCode.Forbidden, "organization.overview.organization_wide_only", client.GetAsync(TestApi.Url(Overview)));
        }
    }
}
