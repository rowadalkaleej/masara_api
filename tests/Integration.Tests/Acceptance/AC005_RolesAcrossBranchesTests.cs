using System.Net;

namespace Integration.Tests.Acceptance;

/// <summary>AC-005: a user can be assigned different roles across multiple branches.</summary>
public sealed class AC005_RolesAcrossBranchesTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Mohamed_GetsTeacherInJeddah_BesideSpecialistInRiyadhAndDammam()
    {
        using HttpClient ahmed = await AhmedAsync();
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);
        Guid branchManager = await Factory.RoleIdAsync("branch_manager");

        Assert.Equal(HttpStatusCode.Created, (await AssignAsync(ahmed, mohamedId, branchManager, Jeddah)).StatusCode);

        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Jeddah);
        Assert.Contains("identity.users.view", await PermissionsAsync(mohamed));
        mohamed.WorkIn(Riyadh);
        Assert.DoesNotContain("identity.users.view", await PermissionsAsync(mohamed));
        Assert.Equal(["DMM", "JED", "RUH"], (await BranchCodesAsync(mohamed)).Order());
    }
}
