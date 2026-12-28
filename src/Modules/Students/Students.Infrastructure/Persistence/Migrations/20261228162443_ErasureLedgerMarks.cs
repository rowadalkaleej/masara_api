using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228162443_ErasureLedgerMarks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "erasure_ledger_marks",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                MadeAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erasure_ledger_marks", x => x.Id);
                table.CheckConstraint("ck_erasure_ledger_marks_one", "\"Id\" = 1");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "erasure_ledger_marks",
            schema: "students");
    }
}
