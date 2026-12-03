using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261203230357_Teaching : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "teacher_grades",
            schema: "education",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                GradeId = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_teacher_grades", x => new { x.UserId, x.GradeId });
                table.ForeignKey(
                    name: "FK_teacher_grades_grades_GradeId",
                    column: x => x.GradeId,
                    principalSchema: "education",
                    principalTable: "grades",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "teacher_specializations",
            schema: "education",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                SpecializationId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_teacher_specializations", x => new { x.UserId, x.SpecializationId });
            });

        migrationBuilder.CreateTable(
            name: "teacher_subjects",
            schema: "education",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_teacher_subjects", x => new { x.UserId, x.SubjectId });
                table.ForeignKey(
                    name: "FK_teacher_subjects_subjects_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "education",
                    principalTable: "subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "teaching_assignments",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                GradeSubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                GradeId = table.Column<Guid>(type: "uuid", nullable: true),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                GroupId = table.Column<Guid>(type: "uuid", nullable: true),
                Role = table.Column<short>(type: "smallint", nullable: false),
                StartTermId = table.Column<Guid>(type: "uuid", nullable: true),
                EndTermId = table.Column<Guid>(type: "uuid", nullable: true),
                Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_teaching_assignments", x => x.Id);
                table.CheckConstraint("ck_teaching_assignments_kind", "(\"Kind\" = 1 AND \"GradeSubjectId\" IS NOT NULL) OR (\"Kind\" = 2 AND \"GroupId\" IS NOT NULL AND \"GradeSubjectId\" IS NULL)");
                table.ForeignKey(
                    name: "FK_teaching_assignments_academic_terms_EndTermId",
                    column: x => x.EndTermId,
                    principalSchema: "education",
                    principalTable: "academic_terms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_teaching_assignments_academic_terms_StartTermId",
                    column: x => x.StartTermId,
                    principalSchema: "education",
                    principalTable: "academic_terms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_teaching_assignments_academic_years_AcademicYearId",
                    column: x => x.AcademicYearId,
                    principalSchema: "education",
                    principalTable: "academic_years",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_teaching_assignments_grade_subjects_GradeSubjectId",
                    column: x => x.GradeSubjectId,
                    principalSchema: "education",
                    principalTable: "grade_subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_teaching_assignments_grades_GradeId",
                    column: x => x.GradeId,
                    principalSchema: "education",
                    principalTable: "grades",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_teaching_assignments_groups_GroupId",
                    column: x => x.GroupId,
                    principalSchema: "education",
                    principalTable: "groups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_teaching_assignments_subjects_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "education",
                    principalTable: "subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_teacher_grades_GradeId",
            schema: "education",
            table: "teacher_grades",
            column: "GradeId");

        migrationBuilder.CreateIndex(
            name: "IX_teacher_specializations_SpecializationId",
            schema: "education",
            table: "teacher_specializations",
            column: "SpecializationId");

        migrationBuilder.CreateIndex(
            name: "IX_teacher_subjects_SubjectId",
            schema: "education",
            table: "teacher_subjects",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "ux_teacher_subjects_primary",
            schema: "education",
            table: "teacher_subjects",
            column: "UserId",
            unique: true,
            filter: "\"IsPrimary\"");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_AcademicYearId",
            schema: "education",
            table: "teaching_assignments",
            column: "AcademicYearId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_BranchId_AcademicYearId_GradeId_Subjec~",
            schema: "education",
            table: "teaching_assignments",
            columns: new[] { "BranchId", "AcademicYearId", "GradeId", "SubjectId" });

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_EndTermId",
            schema: "education",
            table: "teaching_assignments",
            column: "EndTermId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_GradeId",
            schema: "education",
            table: "teaching_assignments",
            column: "GradeId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_GradeSubjectId",
            schema: "education",
            table: "teaching_assignments",
            column: "GradeSubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_GroupId",
            schema: "education",
            table: "teaching_assignments",
            column: "GroupId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_StartTermId",
            schema: "education",
            table: "teaching_assignments",
            column: "StartTermId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_SubjectId",
            schema: "education",
            table: "teaching_assignments",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_teaching_assignments_UserId_AcademicYearId",
            schema: "education",
            table: "teaching_assignments",
            columns: new[] { "UserId", "AcademicYearId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "teacher_grades",
            schema: "education");

        migrationBuilder.DropTable(
            name: "teacher_specializations",
            schema: "education");

        migrationBuilder.DropTable(
            name: "teacher_subjects",
            schema: "education");

        migrationBuilder.DropTable(
            name: "teaching_assignments",
            schema: "education");
    }
}
