using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228065331_StudentOfAMove : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_audit_entries_FromStudentId",
            schema: "conversations",
            table: "audit_entries",
            column: "FromStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_audit_entries_ToStudentId",
            schema: "conversations",
            table: "audit_entries",
            column: "ToStudentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_audit_entries_FromStudentId",
            schema: "conversations",
            table: "audit_entries");

        migrationBuilder.DropIndex(
            name: "IX_audit_entries_ToStudentId",
            schema: "conversations",
            table: "audit_entries");
    }
}
