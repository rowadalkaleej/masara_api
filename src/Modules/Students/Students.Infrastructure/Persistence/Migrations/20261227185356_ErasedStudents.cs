using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227185356_ErasedStudents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "anonymous_students",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Gender = table.Column<short>(type: "smallint", nullable: false),
                City = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                DiagnosisIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                CategoryIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                Broadness = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_students", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "erasures",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Rest = table.Column<bool>(type: "boolean", nullable: false),
                Medical = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ErasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ErasedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erasures", x => x.Id);
                table.CheckConstraint("ck_erasures_parts", "\"Rest\" OR \"Medical\"");
            });

        migrationBuilder.CreateTable(
            name: "files_to_delete",
            schema: "students",
            columns: table => new
            {
                StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_files_to_delete", x => x.StorageKey);
            });

        migrationBuilder.CreateTable(
            name: "anonymous_enrolments",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousStudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                AgeFrom = table.Column<int>(type: "integer", nullable: false),
                AgeTo = table.Column<int>(type: "integer", nullable: false),
                GradeId = table.Column<Guid>(type: "uuid", nullable: true),
                StageId = table.Column<Guid>(type: "uuid", nullable: true),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_enrolments", x => x.Id);
                table.ForeignKey(
                    name: "FK_anonymous_enrolments_anonymous_students_AnonymousStudentId",
                    column: x => x.AnonymousStudentId,
                    principalSchema: "students",
                    principalTable: "anonymous_students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "anonymous_marks",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousStudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                TermSequence = table.Column<int>(type: "integer", nullable: false),
                MaxMark = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                Mark = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                IsAbsent = table.Column<bool>(type: "boolean", nullable: false),
                IsExempt = table.Column<bool>(type: "boolean", nullable: false),
                Period = table.Column<int>(type: "integer", nullable: true),
                MasteryLevelId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_marks", x => x.Id);
                table.ForeignKey(
                    name: "FK_anonymous_marks_anonymous_students_AnonymousStudentId",
                    column: x => x.AnonymousStudentId,
                    principalSchema: "students",
                    principalTable: "anonymous_students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_anonymous_marks_mastery_levels_MasteryLevelId",
                    column: x => x.MasteryLevelId,
                    principalSchema: "students",
                    principalTable: "mastery_levels",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "anonymous_year_results",
            schema: "students",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousStudentId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                ConductMark = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                TotalWeighted = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                Average = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                Gpa = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: true),
                GeneralGradeId = table.Column<Guid>(type: "uuid", nullable: true),
                Result = table.Column<short>(type: "smallint", nullable: true),
                Session = table.Column<int>(type: "integer", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_year_results", x => x.Id);
                table.ForeignKey(
                    name: "FK_anonymous_year_results_anonymous_students_AnonymousStudentId",
                    column: x => x.AnonymousStudentId,
                    principalSchema: "students",
                    principalTable: "anonymous_students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_anonymous_year_results_general_grades_GeneralGradeId",
                    column: x => x.GeneralGradeId,
                    principalSchema: "students",
                    principalTable: "general_grades",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_enrolments_AcademicYearId",
            schema: "students",
            table: "anonymous_enrolments",
            column: "AcademicYearId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_enrolments_AnonymousStudentId",
            schema: "students",
            table: "anonymous_enrolments",
            column: "AnonymousStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_marks_AcademicYearId",
            schema: "students",
            table: "anonymous_marks",
            column: "AcademicYearId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_marks_AnonymousStudentId",
            schema: "students",
            table: "anonymous_marks",
            column: "AnonymousStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_marks_MasteryLevelId",
            schema: "students",
            table: "anonymous_marks",
            column: "MasteryLevelId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_year_results_AcademicYearId",
            schema: "students",
            table: "anonymous_year_results",
            column: "AcademicYearId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_year_results_AnonymousStudentId",
            schema: "students",
            table: "anonymous_year_results",
            column: "AnonymousStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_year_results_GeneralGradeId",
            schema: "students",
            table: "anonymous_year_results",
            column: "GeneralGradeId");

        migrationBuilder.CreateIndex(
            name: "IX_erasures_StudentId",
            schema: "students",
            table: "erasures",
            column: "StudentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "anonymous_enrolments",
            schema: "students");

        migrationBuilder.DropTable(
            name: "anonymous_marks",
            schema: "students");

        migrationBuilder.DropTable(
            name: "anonymous_year_results",
            schema: "students");

        migrationBuilder.DropTable(
            name: "erasures",
            schema: "students");

        migrationBuilder.DropTable(
            name: "files_to_delete",
            schema: "students");

        migrationBuilder.DropTable(
            name: "anonymous_students",
            schema: "students");
    }
}
