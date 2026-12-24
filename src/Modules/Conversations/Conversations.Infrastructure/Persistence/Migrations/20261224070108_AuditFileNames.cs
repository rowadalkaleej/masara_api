using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224070108_AuditFileNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "FileNames",
            schema: "conversations",
            table: "audit_entries",
            type: "text[]",
            nullable: false,
            defaultValue: new string[0]);

        // The files of a message never change, so the entries there are get the names they would have been made with.
        migrationBuilder.Sql("""
            UPDATE conversations.audit_entries e
            SET "FileNames" = ARRAY(
                SELECT a."FileName" FROM conversations.attachments a WHERE a."MessageId" = e."MessageId" ORDER BY a."Position");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FileNames",
            schema: "conversations",
            table: "audit_entries");
    }
}
