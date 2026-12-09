using Identity.Domain.Access;
using Identity.Infrastructure.Access;

namespace Identity.Infrastructure.Tests;

/// <summary>Effective permissions are Platform ∪ active Branch (BR-005; one organization).</summary>
public sealed class UserGrantsTests
{
    private static readonly Guid Riyadh = Guid.NewGuid();
    private static readonly Guid Jeddah = Guid.NewGuid();
    private static readonly Guid Dammam = Guid.NewGuid();

    [Fact]
    public void BranchPermissions_ApplyOnlyInTheirBranch()
    {
        UserGrants sara = new();
        sara.Add(ScopeType.Branch, Riyadh, "identity.users.view");
        sara.Add(ScopeType.Branch, Jeddah, "configuration.settings.view");

        Assert.Equal(["identity.users.view"], sara.EffectiveAt(Riyadh));
        Assert.Equal(["configuration.settings.view"], sara.EffectiveAt(Jeddah));
        Assert.Empty(sara.EffectiveAt(Dammam));
        Assert.Empty(sara.EffectiveAt(null));
        Assert.True(sara.Covers(Riyadh));
        Assert.False(sara.Covers(Dammam));
    }

    [Fact]
    public void PlatformPermissions_ApplyInEveryBranch()
    {
        UserGrants ahmed = new();
        ahmed.Add(ScopeType.Platform, null, "identity.roles.manage");
        ahmed.Add(ScopeType.Platform, null, "configuration.settings.update_global");

        foreach (Guid? branch in new Guid?[] { null, Riyadh, Dammam })
        {
            Assert.Equal(["configuration.settings.update_global", "identity.roles.manage"], ahmed.EffectiveAt(branch).Order());
        }

        Assert.True(ahmed.Covers(Dammam));
    }

    [Fact]
    public void ARoleWithNoPermissions_StillMakesTheBranchTheUsers()
    {
        UserGrants user = new();
        user.Add(ScopeType.Branch, Dammam, null);

        Assert.True(user.Covers(Dammam));
        Assert.Empty(user.EffectiveAt(Dammam));
    }
}
