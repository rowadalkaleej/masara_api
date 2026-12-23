using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261223230142_RemoveDiagnosisPermissions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The first Diagnosis design was retired (masara_docs issue 57): its codes leave every role, custom roles
        // included, and the record of default grants, so a code the new design reuses is granted afresh.
        // 'catalog.diagnoses.manage' is their predecessor, which a removed Diagnosis migration used to convert.
        migrationBuilder.Sql("""
            DELETE FROM identity.role_permissions WHERE "PermissionCode" LIKE 'diagnosis.%' OR "PermissionCode" = 'catalog.diagnoses.manage';
            DELETE FROM identity.system_role_default_grants WHERE "PermissionCode" LIKE 'diagnosis.%' OR "PermissionCode" = 'catalog.diagnoses.manage';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The removed grants are not restored: the codes no longer exist.
    }
}
