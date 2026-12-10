using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209130643_OneOrganization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_user_role_assignments_scope_type",
            schema: "identity",
            table: "user_role_assignments");

        migrationBuilder.DropIndex(
            name: "ux_roles_owner_name",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropCheckConstraint(
            name: "ck_roles_level",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropCheckConstraint(
            name: "ck_roles_owner_scope_id",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropCheckConstraint(
            name: "ck_roles_owner_scope_type",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropCheckConstraint(
            name: "ck_roles_platform_level_owner",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropColumn(
            name: "OwnerScopeId",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropColumn(
            name: "OwnerScopeType",
            schema: "identity",
            table: "roles");

        // The old checks are gone; map the data before the new ones are added.
        migrationBuilder.Sql("""
            -- One organization: everything held at Company level becomes Platform level.
            UPDATE identity.roles SET "Level" = 'Platform' WHERE "Level" = 'Company';
            UPDATE identity.roles SET "NameEn" = 'Organization Administrator', "NormalizedName" = 'ORGANIZATION ADMINISTRATOR'
                WHERE "SystemKey" = 'company_admin';
            DELETE FROM identity.user_role_assignments c
                WHERE c."ScopeType" = 'Company' AND EXISTS (SELECT 1 FROM identity.user_role_assignments p
                    WHERE p."ScopeType" = 'Platform' AND p."UserId" = c."UserId" AND p."RoleId" = c."RoleId");
            UPDATE identity.user_role_assignments SET "ScopeType" = 'Platform', "ScopeId" = NULL WHERE "ScopeType" = 'Company';
            UPDATE identity.security_events SET "ScopeType" = 'Platform', "ScopeId" = NULL WHERE "ScopeType" = 'Company';

            -- R1: removed permission codes go; update_company becomes update_global.
            UPDATE identity.role_permissions c SET "PermissionCode" = 'configuration.settings.update_global'
                WHERE c."PermissionCode" = 'configuration.settings.update_company' AND NOT EXISTS (SELECT 1 FROM identity.role_permissions g
                    WHERE g."RoleId" = c."RoleId" AND g."PermissionCode" = 'configuration.settings.update_global');
            UPDATE identity.system_role_default_grants c SET "PermissionCode" = 'configuration.settings.update_global'
                WHERE c."PermissionCode" = 'configuration.settings.update_company' AND NOT EXISTS (SELECT 1 FROM identity.system_role_default_grants g
                    WHERE g."RoleId" = c."RoleId" AND g."PermissionCode" = 'configuration.settings.update_global');
            DELETE FROM identity.role_permissions WHERE "PermissionCode" IN ('configuration.settings.update_company',
                'education.calendar.manage_branch', 'education.offerings.view', 'education.offerings.manage',
                'organization.company.view', 'organization.company.update', 'organization.company.manage_status');
            DELETE FROM identity.system_role_default_grants WHERE "PermissionCode" IN ('configuration.settings.update_company',
                'education.calendar.manage_branch', 'education.offerings.view', 'education.offerings.manage',
                'organization.company.view', 'organization.company.update', 'organization.company.manage_status');
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_user_role_assignments_scope_type",
            schema: "identity",
            table: "user_role_assignments",
            sql: "\"ScopeType\" IN ('Platform', 'Branch')");

        migrationBuilder.CreateIndex(
            name: "ux_roles_name",
            schema: "identity",
            table: "roles",
            column: "NormalizedName",
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_roles_level",
            schema: "identity",
            table: "roles",
            sql: "\"Level\" IN ('Platform', 'Branch')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_user_role_assignments_scope_type",
            schema: "identity",
            table: "user_role_assignments");

        migrationBuilder.DropIndex(
            name: "ux_roles_name",
            schema: "identity",
            table: "roles");

        migrationBuilder.DropCheckConstraint(
            name: "ck_roles_level",
            schema: "identity",
            table: "roles");

        migrationBuilder.AddColumn<Guid>(
            name: "OwnerScopeId",
            schema: "identity",
            table: "roles",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnerScopeType",
            schema: "identity",
            table: "roles",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddCheckConstraint(
            name: "ck_user_role_assignments_scope_type",
            schema: "identity",
            table: "user_role_assignments",
            sql: "\"ScopeType\" IN ('Platform', 'Company', 'Branch')");

        migrationBuilder.CreateIndex(
            name: "ux_roles_owner_name",
            schema: "identity",
            table: "roles",
            columns: new[] { "OwnerScopeType", "OwnerScopeId", "NormalizedName" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.AddCheckConstraint(
            name: "ck_roles_level",
            schema: "identity",
            table: "roles",
            sql: "\"Level\" IN ('Platform', 'Company', 'Branch')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_roles_owner_scope_id",
            schema: "identity",
            table: "roles",
            sql: "(\"OwnerScopeType\" = 'Platform') = (\"OwnerScopeId\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_roles_owner_scope_type",
            schema: "identity",
            table: "roles",
            sql: "\"OwnerScopeType\" IN ('Platform', 'Company')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_roles_platform_level_owner",
            schema: "identity",
            table: "roles",
            sql: "\"Level\" <> 'Platform' OR \"OwnerScopeType\" = 'Platform'");
    }
}
