using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228182412_StudentSuspensions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "student_suspensions",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                SuspendedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SuspendedBy = table.Column<Guid>(type: "uuid", nullable: true),
                EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EndedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_suspensions", x => x.Id);
                table.ForeignKey(
                    name: "FK_student_suspensions_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_student_suspensions_one_open",
            schema: "students",
            table: "student_suspensions",
            column: "StudentId",
            unique: true,
            filter: "\"EndedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_student_suspensions_StudentId",
            schema: "students",
            table: "student_suspensions",
            column: "StudentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "student_suspensions",
            schema: "students");
    }
}
