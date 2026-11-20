using Identity.Domain.Access;
using Identity.Infrastructure.Access;

namespace Identity.Infrastructure.Tests;

/// <summary>Effective permissions are Platform ∪ Company ∪ active Branch (BR-005, BRD §4.5 example).</summary>
public sealed class UserGrantsTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Riyadh = Guid.NewGuid();
    private static readonly Guid Jeddah = Guid.NewGuid();
    private static readonly Guid Dammam = Guid.NewGuid();

    [Fact]
    public void BranchPermissions_ApplyOnlyInTheirBranch()
    {
        UserGrants sara = new();
        sara.Add(ScopeType.Branch, Riyadh, "identity.users.view");
        sara.Add(ScopeType.Branch, Jeddah, "configuration.settings.view");

        Assert.Equal(["identity.users.view"], sara.EffectiveAt(Company, Riyadh));
        Assert.Equal(["configuration.settings.view"], sara.EffectiveAt(Company, Jeddah));
        Assert.Empty(sara.EffectiveAt(Company, Dammam));
        Assert.Empty(sara.EffectiveAt(Company, null));
        Assert.True(sara.Covers(Company, Riyadh));
        Assert.False(sara.Covers(Company, Dammam));
    }

    [Fact]
    public void CompanyAndPlatformPermissions_ApplyInEveryBranch()
    {
        UserGrants ahmed = new();
        ahmed.Add(ScopeType.Company, Company, "identity.roles.manage");
        ahmed.Add(ScopeType.Platform, null, "configuration.settings.update_global");

        foreach (Guid? branch in new Guid?[] { null, Riyadh, Dammam })
        {
            Assert.Equal(["configuration.settings.update_global", "identity.roles.manage"], ahmed.EffectiveAt(Company, branch).Order());
        }

        Assert.True(ahmed.Covers(Company, Dammam));
        Assert.Empty(ahmed.EffectiveAt(Guid.NewGuid(), null).Except(["configuration.settings.update_global"]));
    }

    [Fact]
    public void ARoleWithNoPermissions_StillMakesTheBranchTheUsers()
    {
        UserGrants user = new();
        user.Add(ScopeType.Branch, Dammam, null);

        Assert.True(user.Covers(Company, Dammam));
        Assert.Empty(user.EffectiveAt(Company, Dammam));
    }
}
