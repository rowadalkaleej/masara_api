using System.Net;

namespace Integration.Tests.Acceptance;

/// <summary>AC-006: users cannot access unauthorized branch information.</summary>
public sealed class AC006_BranchIsolationTests(ApiFactory factory) : AcceptanceBase(factory)
{
    [Fact]
    public async Task Mohamed_CannotWorkInJeddah_NorSeeIt()
    {
        using HttpClient mohamed = await Factory.SignInAsync(ApiFactory.Mohamed, ApiFactory.DemoPassword, Jeddah);

        HttpResponseMessage refused = await mohamed.GetAsync(TestApi.Url("/api/v1/organization/branches"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.scope.branch_not_accessible", await refused.CodeAsync());

        mohamed.WorkIn(Riyadh);
        Assert.Equal(["DMM", "RUH"], (await BranchCodesAsync(mohamed)).Order());
    }

    [Fact]
    public async Task Sara_SeesRiyadhStaff_ButNotTheOrganizationAdministrator()
    {
        using HttpClient sara = await Factory.SignInAsync(ApiFactory.Sara, ApiFactory.DemoPassword, Riyadh);
        Guid ahmedId = await Factory.UserIdAsync(ApiFactory.Ahmed);
        Guid mohamedId = await Factory.UserIdAsync(ApiFactory.Mohamed);

        Assert.Equal(HttpStatusCode.OK, (await sara.GetAsync(TestApi.Url($"/api/v1/identity/users/{mohamedId}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sara.GetAsync(TestApi.Url($"/api/v1/identity/users/{ahmedId}"))).StatusCode);
    }
}
