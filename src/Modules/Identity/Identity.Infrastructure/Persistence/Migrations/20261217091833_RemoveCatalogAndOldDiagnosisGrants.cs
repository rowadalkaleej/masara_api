using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261217091833_RemoveCatalogAndOldDiagnosisGrants : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Diagnosis v2 step 1 (database.md §3, M3): the Catalog module and the old Diagnosis records, evaluations and
        // care team are gone; their codes leave every role. diagnosis.definitions.manage stays (same meaning) and
        // diagnosis.definitions.view is new (granted to the staff roles by the role seeder).
        migrationBuilder.Sql("""
            DELETE FROM identity.role_permissions
            WHERE "PermissionCode" LIKE 'catalog.%'
               OR ("PermissionCode" LIKE 'diagnosis.%' AND "PermissionCode" NOT IN ('diagnosis.definitions.view', 'diagnosis.definitions.manage'));
            DELETE FROM identity.system_role_default_grants
            WHERE "PermissionCode" LIKE 'catalog.%'
               OR ("PermissionCode" LIKE 'diagnosis.%' AND "PermissionCode" NOT IN ('diagnosis.definitions.view', 'diagnosis.definitions.manage'));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The removed grants are not restored: the codes no longer exist.
    }
}
