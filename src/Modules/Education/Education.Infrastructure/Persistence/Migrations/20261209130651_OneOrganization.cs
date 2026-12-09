using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209130651_OneOrganization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            -- One calendar: branch terms (and anything pointing at them) go; at most one Active year (R4).
            DELETE FROM education.teaching_assignments a USING education.academic_terms t
                WHERE t."BranchId" IS NOT NULL AND (a."StartTermId" = t."Id" OR a."EndTermId" = t."Id");
            DELETE FROM education.grade_subject_periods p USING education.academic_terms t
                WHERE t."BranchId" IS NOT NULL AND (p."StartTermId" = t."Id" OR p."EndTermId" = t."Id");
            DELETE FROM education.academic_terms WHERE "BranchId" IS NOT NULL;
            ALTER TABLE education.academic_terms DROP CONSTRAINT ex_terms_no_overlap;
            -- FR-EDU-011: the regular terms of the one calendar never overlap.
            ALTER TABLE education.academic_terms ADD CONSTRAINT ex_terms_no_overlap EXCLUDE USING gist (
                "AcademicYearId" WITH =, daterange("StartDate", "EndDate", '[]') WITH &&) WHERE ("Kind" = 0);
            UPDATE education.academic_years SET "Status" = 2
                WHERE "Status" = 1 AND "Id" <> (SELECT "Id" FROM education.academic_years WHERE "Status" = 1
                    ORDER BY "StartDate" DESC LIMIT 1);
            """);

        migrationBuilder.DropTable(
            name: "branch_academic_years",
            schema: "education");

        migrationBuilder.DropTable(
            name: "branch_offerings",
            schema: "education");

        migrationBuilder.DropIndex(
            name: "ux_subjects_code",
            schema: "education",
            table: "subjects");

        migrationBuilder.DropIndex(
            name: "ix_stages_sequence",
            schema: "education",
            table: "stages");

        migrationBuilder.DropIndex(
            name: "ux_stages_code",
            schema: "education",
            table: "stages");

        migrationBuilder.DropPrimaryKey(
            name: "PK_seed_markers",
            schema: "education",
            table: "seed_markers");

        migrationBuilder.DropIndex(
            name: "ux_programs_code",
            schema: "education",
            table: "programs");

        migrationBuilder.DropIndex(
            name: "ux_grades_code",
            schema: "education",
            table: "grades");

        migrationBuilder.DropIndex(
            name: "IX_academic_years_CompanyId_StartDate",
            schema: "education",
            table: "academic_years");

        migrationBuilder.DropIndex(
            name: "ux_academic_terms_sequence",
            schema: "education",
            table: "academic_terms");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "teaching_assignments");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "subjects");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "stages");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "seed_markers");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "programs");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "grades");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "facilities");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "education",
            table: "academic_years");

        migrationBuilder.DropColumn(
            name: "BranchId",
            schema: "education",
            table: "academic_terms");

        migrationBuilder.AddPrimaryKey(
            name: "PK_seed_markers",
            schema: "education",
            table: "seed_markers",
            columns: new[] { "Type", "Code" });

        migrationBuilder.CreateIndex(
            name: "ux_subjects_code",
            schema: "education",
            table: "subjects",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_stages_sequence",
            schema: "education",
            table: "stages",
            column: "Sequence");

        migrationBuilder.CreateIndex(
            name: "ux_stages_code",
            schema: "education",
            table: "stages",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_programs_code",
            schema: "education",
            table: "programs",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_grades_code",
            schema: "education",
            table: "grades",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_academic_years_StartDate",
            schema: "education",
            table: "academic_years",
            column: "StartDate");

        migrationBuilder.CreateIndex(
            name: "ux_academic_years_active",
            schema: "education",
            table: "academic_years",
            column: "Status",
            unique: true,
            filter: "\"Status\" = 1");

        migrationBuilder.CreateIndex(
            name: "ux_academic_terms_sequence",
            schema: "education",
            table: "academic_terms",
            columns: new[] { "AcademicYearId", "Sequence" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_subjects_code",
            schema: "education",
            table: "subjects");

        migrationBuilder.DropIndex(
            name: "ix_stages_sequence",
            schema: "education",
            table: "stages");

        migrationBuilder.DropIndex(
            name: "ux_stages_code",
            schema: "education",
            table: "stages");

        migrationBuilder.DropPrimaryKey(
            name: "PK_seed_markers",
            schema: "education",
            table: "seed_markers");

        migrationBuilder.DropIndex(
            name: "ux_programs_code",
            schema: "education",
            table: "programs");

        migrationBuilder.DropIndex(
            name: "ux_grades_code",
            schema: "education",
            table: "grades");

        migrationBuilder.DropIndex(
            name: "IX_academic_years_StartDate",
            schema: "education",
            table: "academic_years");

        migrationBuilder.DropIndex(
            name: "ux_academic_years_active",
            schema: "education",
            table: "academic_years");

        migrationBuilder.DropIndex(
            name: "ux_academic_terms_sequence",
            schema: "education",
            table: "academic_terms");

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "teaching_assignments",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "subjects",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "stages",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "seed_markers",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "programs",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "groups",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "grades",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "grade_subjects",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "facilities",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "education",
            table: "academic_years",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "BranchId",
            schema: "education",
            table: "academic_terms",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_seed_markers",
            schema: "education",
            table: "seed_markers",
            columns: new[] { "CompanyId", "Type", "Code" });

        migrationBuilder.CreateTable(
            name: "branch_academic_years",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ClosedBy = table.Column<Guid>(type: "uuid", nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StartedBy = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_branch_academic_years", x => x.Id);
                table.ForeignKey(
                    name: "FK_branch_academic_years_academic_years_AcademicYearId",
                    column: x => x.AcademicYearId,
                    principalSchema: "education",
                    principalTable: "academic_years",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "branch_offerings",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: true),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                DefinitionId = table.Column<Guid>(type: "uuid", nullable: false, computedColumnSql: "coalesce(\"StageId\", \"GradeId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\")", stored: true),
                GradeId = table.Column<Guid>(type: "uuid", nullable: true),
                GradeSubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                NoteAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                NoteEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                StageId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true),
                UnavailableUntil = table.Column<DateOnly>(type: "date", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_branch_offerings", x => x.Id);
                table.CheckConstraint("ck_branch_offerings_target", "(\"Kind\" = 0 AND \"StageId\" IS NOT NULL AND num_nonnulls(\"GradeId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 1 AND \"GradeId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 2 AND \"SubjectId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"ProgramId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 3 AND \"ProgramId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"SubjectId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 4 AND \"GradeSubjectId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"SubjectId\", \"ProgramId\") = 0)");
                table.ForeignKey(
                    name: "FK_branch_offerings_grade_subjects_GradeSubjectId",
                    column: x => x.GradeSubjectId,
                    principalSchema: "education",
                    principalTable: "grade_subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_branch_offerings_grades_GradeId",
                    column: x => x.GradeId,
                    principalSchema: "education",
                    principalTable: "grades",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_branch_offerings_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_branch_offerings_stages_StageId",
                    column: x => x.StageId,
                    principalSchema: "education",
                    principalTable: "stages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_branch_offerings_subjects_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "education",
                    principalTable: "subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_subjects_code",
            schema: "education",
            table: "subjects",
            columns: new[] { "CompanyId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_stages_sequence",
            schema: "education",
            table: "stages",
            columns: new[] { "CompanyId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "ux_stages_code",
            schema: "education",
            table: "stages",
            columns: new[] { "CompanyId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_programs_code",
            schema: "education",
            table: "programs",
            columns: new[] { "CompanyId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_grades_code",
            schema: "education",
            table: "grades",
            columns: new[] { "CompanyId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_academic_years_CompanyId_StartDate",
            schema: "education",
            table: "academic_years",
            columns: new[] { "CompanyId", "StartDate" });

        migrationBuilder.CreateIndex(
            name: "ux_academic_terms_sequence",
            schema: "education",
            table: "academic_terms",
            columns: new[] { "AcademicYearId", "BranchId", "Sequence" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_branch_academic_years_AcademicYearId",
            schema: "education",
            table: "branch_academic_years",
            column: "AcademicYearId");

        migrationBuilder.CreateIndex(
            name: "IX_branch_academic_years_BranchId_AcademicYearId",
            schema: "education",
            table: "branch_academic_years",
            columns: new[] { "BranchId", "AcademicYearId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_branch_current_year",
            schema: "education",
            table: "branch_academic_years",
            column: "BranchId",
            unique: true,
            filter: "\"Status\" = 1");

        migrationBuilder.CreateIndex(
            name: "IX_branch_offerings_GradeId",
            schema: "education",
            table: "branch_offerings",
            column: "GradeId");

        migrationBuilder.CreateIndex(
            name: "IX_branch_offerings_GradeSubjectId",
            schema: "education",
            table: "branch_offerings",
            column: "GradeSubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_branch_offerings_Kind_DefinitionId",
            schema: "education",
            table: "branch_offerings",
            columns: new[] { "Kind", "DefinitionId" });

        migrationBuilder.CreateIndex(
            name: "IX_branch_offerings_ProgramId",
            schema: "education",
            table: "branch_offerings",
            column: "ProgramId");

        migrationBuilder.CreateIndex(
            name: "IX_branch_offerings_StageId",
            schema: "education",
            table: "branch_offerings",
            column: "StageId");

        migrationBuilder.CreateIndex(
            name: "IX_branch_offerings_SubjectId",
            schema: "education",
            table: "branch_offerings",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "ux_branch_offerings",
            schema: "education",
            table: "branch_offerings",
            columns: new[] { "BranchId", "Kind", "DefinitionId", "AcademicYearId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
    }
}
