using BuildingBlocks;
using Identity.Domain.Access;
using Identity.Domain.Roles;
using Identity.Infrastructure.Permissions;

namespace Identity.Infrastructure.Tests;

/// <summary>What only the Organization Administrator may do, such as erasing a student. The Platform Administrator goes without it and cannot take it.</summary>
public class OrganizationAdministratorOnlyTests
{
    private const string Decide = "school.decide";
    private const string Edit = "school.edit";

    private static readonly PermissionCatalog Catalog = new(
        [new ModulePermissionsSet("School", [new(Decide, PermissionLevel.Platform, IsOrganizationAdministratorOnly: true), new(Edit, PermissionLevel.Platform)])]);

    private static readonly Role Platform = SystemRole(SystemRoleKeys.PlatformAdministrator);
    private static readonly Role Organization = SystemRole(SystemRoleKeys.OrganizationAdministrator, Decide, Edit);
    private static readonly HashSet<string> HeldByPlatform = [Edit];
    private static readonly HashSet<string> HeldByOrganization = [Edit, Decide];

    private static Role SystemRole(string key, params string[] codes)
    {
        var role = Role.CreateSystem(key, key, key, ScopeType.Platform, DateTimeOffset.UnixEpoch);
        role.ReplacePermissions(codes);
        return role;
    }

    [Fact]
    public void OnlyTheOrganizationAdministrator_HoldsItByDefault()
    {
        Assert.Equal([Edit], Catalog.CodesOf(Platform));
        Assert.Equal([Decide, Edit], Catalog.CodesOf(Organization).Order(StringComparer.Ordinal));
        // One that an older release gave is taken away at start-up.
        Assert.True(Catalog.IsWithheldFrom(Platform, Decide));
        Assert.False(Catalog.IsWithheldFrom(Organization, Decide));
    }

    [Fact]
    public void NobodyPutsItIntoAnotherRole_AlsoNotWhoHoldsIt()
    {
        Role custom = SystemRole(SystemRoleKeys.HeadSpecialEducationSupervisor);
        foreach (HashSet<string> held in new[] { HeldByPlatform, HeldByOrganization })
        {
            Assert.False(Catalog.MayGive(held, Decide, null));
            Assert.False(Catalog.MayGive(held, Decide, custom));
            Assert.False(Catalog.MayGive(held, Decide, Platform));
            Assert.True(Catalog.MayGive(held, Edit, custom));
        }
    }

    /// <summary>Somebody has to appoint the first Organization Administrator.</summary>
    [Fact]
    public void ThePlatformAdministrator_AppointsAnOrganizationAdministrator_ButNotThemselves()
    {
        Assert.True(Catalog.MayGive(HeldByPlatform, Decide, Organization));
        Assert.True(Catalog.WouldGiveThemselves(HeldByPlatform, Organization));
        Assert.False(Catalog.WouldGiveThemselves(HeldByOrganization, Organization));
        Assert.False(Catalog.WouldGiveThemselves(HeldByPlatform, SystemRole(SystemRoleKeys.BranchManager, Edit)));
    }
}
