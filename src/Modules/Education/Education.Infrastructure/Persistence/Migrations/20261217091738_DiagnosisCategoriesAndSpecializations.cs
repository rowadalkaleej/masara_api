using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261217091738_DiagnosisCategoriesAndSpecializations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Diagnosis v2 step 1 (database.md §2, M2): Catalog domains and specializations are gone, and no data is kept
        // (A3). Groups and programmes now serve diagnosis categories (O3); specializations move to this schema (O2).
        migrationBuilder.Sql("DELETE FROM education.teacher_specializations;");
        migrationBuilder.Sql("DELETE FROM education.program_specializations;");
        migrationBuilder.Sql("UPDATE education.groups SET \"Domains\" = '[]'::jsonb;");
        migrationBuilder.Sql(
            "UPDATE education.programs SET \"Links\" = (\"Links\" - 'domains') || '{\"diagnosisCategories\": [], \"specializations\": []}'::jsonb;");

        migrationBuilder.DropTable(
            name: "group_domains",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_domains",
            schema: "education");

        migrationBuilder.RenameColumn(
            name: "Domains",
            schema: "education",
            table: "groups",
            newName: "DiagnosisCategories");

        migrationBuilder.CreateTable(
            name: "group_diagnosis_categories",
            schema: "education",
            columns: table => new
            {
                GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisCategoryId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_group_diagnosis_categories", x => new { x.GroupId, x.DiagnosisCategoryId });
                table.ForeignKey(
                    name: "FK_group_diagnosis_categories_groups_GroupId",
                    column: x => x.GroupId,
                    principalSchema: "education",
                    principalTable: "groups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "program_diagnosis_categories",
            schema: "education",
            columns: table => new
            {
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisCategoryId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_program_diagnosis_categories", x => new { x.ProgramId, x.DiagnosisCategoryId });
                table.ForeignKey(
                    name: "FK_program_diagnosis_categories_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "specializations",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_specializations", x => x.Id);
                table.CheckConstraint("ck_specializations_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_specializations_status", "\"Status\" IN (0, 1)");
            });

        migrationBuilder.CreateTable(
            name: "teacher_diagnoses",
            schema: "education",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_teacher_diagnoses", x => new { x.UserId, x.DiagnosisId });
            });

        migrationBuilder.CreateIndex(
            name: "IX_group_diagnosis_categories_DiagnosisCategoryId",
            schema: "education",
            table: "group_diagnosis_categories",
            column: "DiagnosisCategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_program_diagnosis_categories_DiagnosisCategoryId",
            schema: "education",
            table: "program_diagnosis_categories",
            column: "DiagnosisCategoryId");

        migrationBuilder.CreateIndex(
            name: "ux_specializations_code",
            schema: "education",
            table: "specializations",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_teacher_diagnoses_DiagnosisId",
            schema: "education",
            table: "teacher_diagnoses",
            column: "DiagnosisId");

        migrationBuilder.AddForeignKey(
            name: "FK_program_specializations_specializations_SpecializationId",
            schema: "education",
            table: "program_specializations",
            column: "SpecializationId",
            principalSchema: "education",
            principalTable: "specializations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_teacher_specializations_specializations_SpecializationId",
            schema: "education",
            table: "teacher_specializations",
            column: "SpecializationId",
            principalSchema: "education",
            principalTable: "specializations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_program_specializations_specializations_SpecializationId",
            schema: "education",
            table: "program_specializations");

        migrationBuilder.DropForeignKey(
            name: "FK_teacher_specializations_specializations_SpecializationId",
            schema: "education",
            table: "teacher_specializations");

        migrationBuilder.DropTable(
            name: "group_diagnosis_categories",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_diagnosis_categories",
            schema: "education");

        migrationBuilder.DropTable(
            name: "specializations",
            schema: "education");

        migrationBuilder.DropTable(
            name: "teacher_diagnoses",
            schema: "education");

        migrationBuilder.RenameColumn(
            name: "DiagnosisCategories",
            schema: "education",
            table: "groups",
            newName: "Domains");

        migrationBuilder.CreateTable(
            name: "group_domains",
            schema: "education",
            columns: table => new
            {
                GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_group_domains", x => new { x.GroupId, x.DomainId });
                table.ForeignKey(
                    name: "FK_group_domains_groups_GroupId",
                    column: x => x.GroupId,
                    principalSchema: "education",
                    principalTable: "groups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "program_domains",
            schema: "education",
            columns: table => new
            {
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_program_domains", x => new { x.ProgramId, x.DomainId });
                table.ForeignKey(
                    name: "FK_program_domains_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_group_domains_DomainId",
            schema: "education",
            table: "group_domains",
            column: "DomainId");

        migrationBuilder.CreateIndex(
            name: "IX_program_domains_DomainId",
            schema: "education",
            table: "program_domains",
            column: "DomainId");
    }
}
