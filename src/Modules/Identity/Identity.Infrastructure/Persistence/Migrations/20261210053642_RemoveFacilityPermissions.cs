using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261210053642_RemoveFacilityPermissions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Facilities were removed from the application (plans/remove-facilities): their codes leave every role.
        migrationBuilder.Sql("""
            DELETE FROM identity.role_permissions WHERE "PermissionCode" IN ('education.facilities.view', 'education.facilities.manage');
            DELETE FROM identity.system_role_default_grants WHERE "PermissionCode" IN ('education.facilities.view', 'education.facilities.manage');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The removed grants are not restored: the codes no longer exist.
    }
}
