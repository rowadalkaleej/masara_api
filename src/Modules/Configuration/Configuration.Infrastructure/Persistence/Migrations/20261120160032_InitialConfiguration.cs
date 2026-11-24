using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Configuration.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261120160032_InitialConfiguration : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "configuration");

        migrationBuilder.CreateTable(
            name: "setting_definitions",
            schema: "configuration",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Module = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ValueType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                DefaultValue = table.Column<string>(type: "jsonb", nullable: true),
                Constraints = table.Column<string>(type: "jsonb", nullable: true),
                OverridableAt = table.Column<short>(type: "smallint", nullable: false),
                EditableFrom = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                IsSensitive = table.Column<bool>(type: "boolean", nullable: false),
                IsVisible = table.Column<bool>(type: "boolean", nullable: false),
                DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_setting_definitions", x => x.Key);
                table.CheckConstraint("ck_setting_definitions_category", "\"Category\" in ('General', 'Localization', 'Branding', 'Security', 'Notifications', 'Academic', 'Attendance', 'StudentManagement', 'SpecialEducation', 'Documents')");
                table.CheckConstraint("ck_setting_definitions_editable_from", "\"EditableFrom\" in ('Global', 'Company', 'Branch')");
                table.CheckConstraint("ck_setting_definitions_key", "\"Key\" ~ '^[a-z]+(\\.[a-zA-Z0-9]+)+$'");
                table.CheckConstraint("ck_setting_definitions_value_type", "\"ValueType\" in ('String', 'Text', 'Integer', 'Decimal', 'Boolean', 'Enum', 'Time', 'Date', 'Color', 'Url', 'Email', 'TimeZone', 'Language', 'Json')");
            });

        migrationBuilder.CreateTable(
            name: "setting_values",
            schema: "configuration",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DefinitionKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                ScopeLevel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                ScopeId = table.Column<Guid>(type: "uuid", nullable: true),
                Value = table.Column<string>(type: "jsonb", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_setting_values", x => x.Id);
                table.CheckConstraint("ck_setting_values_scope_id", "(\"ScopeLevel\" = 'Global') = (\"ScopeId\" IS NULL)");
                table.CheckConstraint("ck_setting_values_scope_level", "\"ScopeLevel\" in ('Global', 'Company', 'Branch')");
                table.ForeignKey(
                    name: "FK_setting_values_setting_definitions_DefinitionKey",
                    column: x => x.DefinitionKey,
                    principalSchema: "configuration",
                    principalTable: "setting_definitions",
                    principalColumn: "Key",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_setting_values_scope",
            schema: "configuration",
            table: "setting_values",
            columns: new[] { "ScopeLevel", "ScopeId" });

        migrationBuilder.CreateIndex(
            name: "ux_setting_values_key_scope",
            schema: "configuration",
            table: "setting_values",
            columns: new[] { "DefinitionKey", "ScopeLevel", "ScopeId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "setting_values",
            schema: "configuration");

        migrationBuilder.DropTable(
            name: "setting_definitions",
            schema: "configuration");
    }
}
