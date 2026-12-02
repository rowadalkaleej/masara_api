using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261201110801_GradeSubjectPeriods : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "grade_subject_periods",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                GradeSubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                StartTermId = table.Column<Guid>(type: "uuid", nullable: true),
                EndTermId = table.Column<Guid>(type: "uuid", nullable: true),
                Requirement = table.Column<short>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_grade_subject_periods", x => x.Id);
                table.ForeignKey(
                    name: "FK_grade_subject_periods_academic_terms_EndTermId",
                    column: x => x.EndTermId,
                    principalSchema: "education",
                    principalTable: "academic_terms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_grade_subject_periods_academic_terms_StartTermId",
                    column: x => x.StartTermId,
                    principalSchema: "education",
                    principalTable: "academic_terms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_grade_subject_periods_grade_subjects_GradeSubjectId",
                    column: x => x.GradeSubjectId,
                    principalSchema: "education",
                    principalTable: "grade_subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_grade_subject_periods_EndTermId",
            schema: "education",
            table: "grade_subject_periods",
            column: "EndTermId");

        migrationBuilder.CreateIndex(
            name: "IX_grade_subject_periods_GradeSubjectId",
            schema: "education",
            table: "grade_subject_periods",
            column: "GradeSubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_grade_subject_periods_StartTermId",
            schema: "education",
            table: "grade_subject_periods",
            column: "StartTermId");

        // Every running association applies "since before terms were tracked"; switched-off ones get no period.
        migrationBuilder.Sql("""
            INSERT INTO education.grade_subject_periods ("Id", "GradeSubjectId", "StartTermId", "EndTermId", "Requirement")
            SELECT gen_random_uuid(), "Id", NULL, NULL, "Requirement" FROM education.grade_subjects WHERE "IsActive";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "grade_subject_periods",
            schema: "education");
    }
}
