using Identity.Contracts.Access;
using Identity.Domain.Access;
using Identity.Infrastructure.Access;

namespace Identity.Infrastructure.Tests;

/// <summary>The Parent role gives the Guardian portal and any other role the Staff portal.</summary>
public sealed class PortalGrantsTests
{
    private static readonly Guid Riyadh = Guid.NewGuid();

    [Fact]
    public void EachPortal_HasTheGrantsOfItsRoles_AndTheUnionHasAll()
    {
        PortalGrants salma = new();
        salma.Add("teacher", ScopeType.Branch, Riyadh, "education.groups.view");
        salma.Add("parent", ScopeType.Platform, null, "students.my_children.view");

        Assert.Equal([Portal.Staff, Portal.Guardian], salma.Portals);
        Assert.Equal(["education.groups.view"], salma.Of(Portal.Staff).EffectiveAt(Riyadh));
        Assert.Equal(["students.my_children.view"], salma.Of(Portal.Guardian).EffectiveAt(Riyadh));
        Assert.Equal(["education.groups.view", "students.my_children.view"], salma.All.EffectiveAt(Riyadh).Order());
        Assert.Null(salma.Resolve(null));
        Assert.Equal(Portal.Staff, salma.Resolve(Portal.Staff));
        Assert.Equal(Portal.Guardian, salma.Resolve(Portal.Guardian));
    }

    [Theory]
    [InlineData("parent", Portal.Guardian)]
    [InlineData("teacher", Portal.Staff)]
    [InlineData(null, Portal.Staff)]
    public void WithOneKindOfRole_EveryRequestGivesThatPortal(string? roleSystemKey, Portal held)
    {
        PortalGrants user = new();
        user.Add(roleSystemKey, ScopeType.Platform, null, null);

        Assert.Equal([held], user.Portals);
        Assert.Equal(held, user.Resolve(Portal.Staff));
        Assert.Equal(held, user.Resolve(Portal.Guardian));
    }

    [Fact]
    public void WithoutRoles_NoPortalIsHeld()
    {
        PortalGrants nobody = new();

        Assert.Empty(nobody.Portals);
        Assert.Null(nobody.Resolve(Portal.Staff));
    }
}
