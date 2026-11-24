using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Configuration.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261120161246_SettingChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "setting_changes",
            schema: "configuration",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DefinitionKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ScopeLevel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                ScopeId = table.Column<Guid>(type: "uuid", nullable: true),
                ChangeType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                OldValue = table.Column<string>(type: "jsonb", nullable: true),
                NewValue = table.Column<string>(type: "jsonb", nullable: true),
                Masked = table.Column<bool>(type: "boolean", nullable: false),
                ChangedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ChangedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_setting_changes", x => x.Id);
                table.CheckConstraint("ck_setting_changes_change_type", "\"ChangeType\" in ('GlobalUpdated', 'OverrideSet', 'OverrideUpdated', 'OverrideRemoved')");
                table.CheckConstraint("ck_setting_changes_masked", "NOT \"Masked\" OR (\"OldValue\" IS NULL AND \"NewValue\" IS NULL)");
                table.CheckConstraint("ck_setting_changes_scope_level", "\"ScopeLevel\" in ('Global', 'Company', 'Branch')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_setting_changes_changed_at",
            schema: "configuration",
            table: "setting_changes",
            column: "ChangedAt",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_setting_changes_key",
            schema: "configuration",
            table: "setting_changes",
            columns: new[] { "DefinitionKey", "ChangedAt" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_setting_changes_scope",
            schema: "configuration",
            table: "setting_changes",
            columns: new[] { "ScopeLevel", "ScopeId", "ChangedAt" },
            descending: new[] { false, false, true });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "setting_changes",
            schema: "configuration");
    }
}
