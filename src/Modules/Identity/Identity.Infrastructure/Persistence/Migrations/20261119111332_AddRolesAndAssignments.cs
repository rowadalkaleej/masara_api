using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261119111332_AddRolesAndAssignments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events");

        migrationBuilder.CreateTable(
            name: "roles",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NormalizedName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                OwnerScopeType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                OwnerScopeId = table.Column<Guid>(type: "uuid", nullable: true),
                IsSystem = table.Column<bool>(type: "boolean", nullable: false),
                SystemKey = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                DeactivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DeactivatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                PermissionsUpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_roles", x => x.Id);
                table.CheckConstraint("ck_roles_level", "\"Level\" IN ('Platform', 'Company', 'Branch')");
                table.CheckConstraint("ck_roles_owner_scope_id", "(\"OwnerScopeType\" = 'Platform') = (\"OwnerScopeId\" IS NULL)");
                table.CheckConstraint("ck_roles_owner_scope_type", "\"OwnerScopeType\" IN ('Platform', 'Company')");
                table.CheckConstraint("ck_roles_platform_level_owner", "\"Level\" <> 'Platform' OR \"OwnerScopeType\" = 'Platform'");
            });

        migrationBuilder.CreateTable(
            name: "role_permissions",
            schema: "identity",
            columns: table => new
            {
                RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                PermissionCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_role_permissions", x => new { x.RoleId, x.PermissionCode });
                table.ForeignKey(
                    name: "FK_role_permissions_roles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "identity",
                    principalTable: "roles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "user_role_assignments",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                ScopeType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ScopeId = table.Column<Guid>(type: "uuid", nullable: true),
                AssignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AssignedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_role_assignments", x => x.Id);
                table.CheckConstraint("ck_user_role_assignments_scope_id", "(\"ScopeType\" = 'Platform') = (\"ScopeId\" IS NULL)");
                table.CheckConstraint("ck_user_role_assignments_scope_type", "\"ScopeType\" IN ('Platform', 'Company', 'Branch')");
                table.ForeignKey(
                    name: "FK_user_role_assignments_roles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "identity",
                    principalTable: "roles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_user_role_assignments_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events",
            sql: "\"Type\" IN ('LoginSucceeded', 'LoginFailed', 'LoggedOut', 'SessionRevoked', 'AccountLockedOut', 'PasswordChanged', 'PasswordResetRequested', 'PasswordResetCompleted', 'PasswordResetByAdmin', 'UserCreated', 'UserActivated', 'UserDeactivated', 'RoleAssigned', 'RoleUnassigned', 'RolePermissionsChanged', 'RoleCreated', 'RoleDeactivated', 'AccessRevokedByAdmin', 'RoleActivated', 'RoleUpdated')");

        migrationBuilder.CreateIndex(
            name: "IX_role_permissions_PermissionCode",
            schema: "identity",
            table: "role_permissions",
            column: "PermissionCode");

        migrationBuilder.CreateIndex(
            name: "IX_roles_IsActive",
            schema: "identity",
            table: "roles",
            column: "IsActive");

        migrationBuilder.CreateIndex(
            name: "ux_roles_owner_name",
            schema: "identity",
            table: "roles",
            columns: new[] { "OwnerScopeType", "OwnerScopeId", "NormalizedName" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "ux_roles_system_key",
            schema: "identity",
            table: "roles",
            column: "SystemKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_user_role_assignments_RoleId",
            schema: "identity",
            table: "user_role_assignments",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "IX_user_role_assignments_ScopeType_ScopeId",
            schema: "identity",
            table: "user_role_assignments",
            columns: new[] { "ScopeType", "ScopeId" });

        migrationBuilder.CreateIndex(
            name: "ux_user_role_assignments_user_role_scope",
            schema: "identity",
            table: "user_role_assignments",
            columns: new[] { "UserId", "RoleId", "ScopeType", "ScopeId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "role_permissions",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "user_role_assignments",
            schema: "identity");

        migrationBuilder.DropTable(
            name: "roles",
            schema: "identity");

        migrationBuilder.DropCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events");

        migrationBuilder.AddCheckConstraint(
            name: "ck_security_events_type",
            schema: "identity",
            table: "security_events",
            sql: "\"Type\" IN ('LoginSucceeded', 'LoginFailed', 'LoggedOut', 'SessionRevoked', 'AccountLockedOut', 'PasswordChanged', 'PasswordResetRequested', 'PasswordResetCompleted', 'PasswordResetByAdmin', 'UserCreated', 'UserActivated', 'UserDeactivated', 'RoleAssigned', 'RoleUnassigned', 'RolePermissionsChanged', 'RoleCreated', 'RoleDeactivated', 'AccessRevokedByAdmin')");
    }
}
