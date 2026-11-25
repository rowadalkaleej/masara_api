using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261125051835_AddSystemRoleDefaultGrants : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "system_role_default_grants",
            schema: "identity",
            columns: table => new
            {
                RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                PermissionCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_system_role_default_grants", x => new { x.RoleId, x.PermissionCode });
                table.ForeignKey(
                    name: "FK_system_role_default_grants_roles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "identity",
                    principalTable: "roles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // Baseline for databases created before this table: the defaults each system role had before the
        // Educational Foundation release, and whatever it holds now, count as already granted. The seeder then
        // grants only the Education and Catalog defaults those roles never received, and never re-adds a
        // default an administrator removed.
        migrationBuilder.Sql(
            """
            INSERT INTO identity.system_role_default_grants ("RoleId", "PermissionCode")
            SELECT p."RoleId", p."PermissionCode"
            FROM identity.role_permissions p
            JOIN identity.roles r ON r."Id" = p."RoleId"
            WHERE r."IsSystem" AND r."SystemKey" NOT IN ('platform_admin', 'company_admin')
            ON CONFLICT DO NOTHING;

            INSERT INTO identity.system_role_default_grants ("RoleId", "PermissionCode")
            SELECT r."Id", d.code
            FROM identity.roles r
            JOIN (VALUES
                ('branch_manager', 'identity.users.view'), ('branch_manager', 'identity.users.create'),
                ('branch_manager', 'identity.users.update'), ('branch_manager', 'identity.users.activate'),
                ('branch_manager', 'identity.users.reset_password'), ('branch_manager', 'identity.roles.view'),
                ('branch_manager', 'identity.access.assign'), ('branch_manager', 'identity.sessions.manage'),
                ('branch_manager', 'identity.security_events.view'), ('branch_manager', 'organization.branches.view'),
                ('branch_manager', 'organization.branches.update'), ('branch_manager', 'configuration.settings.view'),
                ('branch_manager', 'configuration.settings.manage_branch_overrides'),
                ('branch_manager', 'configuration.history.view'), ('branch_manager', 'audit.view'),
                ('teacher', 'organization.branches.view'), ('teacher', 'configuration.settings.view'),
                ('specialist', 'organization.branches.view'), ('specialist', 'configuration.settings.view'),
                ('administrative_staff', 'identity.users.view'), ('administrative_staff', 'organization.branches.view'),
                ('administrative_staff', 'configuration.settings.view')
            ) AS d(role_key, code) ON d.role_key = r."SystemKey"
            WHERE r."IsSystem"
            ON CONFLICT DO NOTHING;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "system_role_default_grants",
            schema: "identity");
    }
}
