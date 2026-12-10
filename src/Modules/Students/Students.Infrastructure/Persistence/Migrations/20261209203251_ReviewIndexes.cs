using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209203251_ReviewIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_students_FullNameEn",
            schema: "students",
            table: "students",
            column: "FullNameEn")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "IX_students_StudentNumber_trgm",
            schema: "students",
            table: "students",
            column: "StudentNumber")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "IX_enrolments_GroupId_AcademicYearId",
            schema: "students",
            table: "enrolments",
            columns: new[] { "GroupId", "AcademicYearId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_students_FullNameEn",
            schema: "students",
            table: "students");

        migrationBuilder.DropIndex(
            name: "IX_students_StudentNumber_trgm",
            schema: "students",
            table: "students");

        migrationBuilder.DropIndex(
            name: "IX_enrolments_GroupId_AcademicYearId",
            schema: "students",
            table: "enrolments");
    }
}
