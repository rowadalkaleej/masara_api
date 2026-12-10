using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Configuration.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209130646_OneOrganization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- One organization: a Company value becomes the Global value (it was the effective one).
            DELETE FROM configuration.setting_values g
                WHERE g."ScopeLevel" = 'Global' AND EXISTS (SELECT 1 FROM configuration.setting_values c
                    WHERE c."ScopeLevel" = 'Company' AND c."DefinitionKey" = g."DefinitionKey");
            UPDATE configuration.setting_values SET "ScopeLevel" = 'Global', "ScopeId" = NULL WHERE "ScopeLevel" = 'Company';
            UPDATE configuration.setting_changes SET "ScopeLevel" = 'Global', "ScopeId" = NULL WHERE "ScopeLevel" = 'Company';
            UPDATE configuration.setting_definitions SET "EditableFrom" = 'Global' WHERE "EditableFrom" = 'Company';
            UPDATE configuration.setting_definitions SET "OverridableAt" = "OverridableAt" & 2;

            -- R3: branch terms are gone, so is the setting that allowed them.
            DELETE FROM configuration.setting_values WHERE "DefinitionKey" = 'academic.branchTermsAllowed';
            """);

        migrationBuilder.DropCheckConstraint(
            name: "ck_setting_values_scope_level",
            schema: "configuration",
            table: "setting_values");

        migrationBuilder.DropCheckConstraint(
            name: "ck_setting_definitions_editable_from",
            schema: "configuration",
            table: "setting_definitions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_setting_changes_scope_level",
            schema: "configuration",
            table: "setting_changes");

        migrationBuilder.AddCheckConstraint(
            name: "ck_setting_values_scope_level",
            schema: "configuration",
            table: "setting_values",
            sql: "\"ScopeLevel\" in ('Global', 'Branch')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_setting_definitions_editable_from",
            schema: "configuration",
            table: "setting_definitions",
            sql: "\"EditableFrom\" in ('Global', 'Branch')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_setting_changes_scope_level",
            schema: "configuration",
            table: "setting_changes",
            sql: "\"ScopeLevel\" in ('Global', 'Branch')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_setting_values_scope_level",
            schema: "configuration",
            table: "setting_values");

        migrationBuilder.DropCheckConstraint(
            name: "ck_setting_definitions_editable_from",
            schema: "configuration",
            table: "setting_definitions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_setting_changes_scope_level",
            schema: "configuration",
            table: "setting_changes");

        migrationBuilder.AddCheckConstraint(
            name: "ck_setting_values_scope_level",
            schema: "configuration",
            table: "setting_values",
            sql: "\"ScopeLevel\" in ('Global', 'Company', 'Branch')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_setting_definitions_editable_from",
            schema: "configuration",
            table: "setting_definitions",
            sql: "\"EditableFrom\" in ('Global', 'Company', 'Branch')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_setting_changes_scope_level",
            schema: "configuration",
            table: "setting_changes",
            sql: "\"ScopeLevel\" in ('Global', 'Company', 'Branch')");
    }
}
