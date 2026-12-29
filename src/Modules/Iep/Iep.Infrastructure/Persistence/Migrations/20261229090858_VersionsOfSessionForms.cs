using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <summary>The version of a session form that an IEP holds. Every form has version 1 since the upgrade of the catalog, with what it asked before, so every IEP that
/// was activated holds that one. A Draft holds none: it asks the latest.</summary>
internal partial class _20261229090858_VersionsOfSessionForms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Version",
            schema: "iep",
            table: "iep_session_forms",
            type: "integer",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE iep.iep_session_forms f SET "Version" = 1
                FROM iep.ieps i WHERE i."Id" = f."IepId" AND i."Status" <> 'Draft';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Version",
            schema: "iep",
            table: "iep_session_forms");
    }
}
