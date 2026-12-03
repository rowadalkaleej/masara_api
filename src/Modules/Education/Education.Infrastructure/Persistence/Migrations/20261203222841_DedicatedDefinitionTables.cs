using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261203222841_DedicatedDefinitionTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_definition_seed_markers",
            schema: "education",
            table: "definition_seed_markers");

        migrationBuilder.RenameTable(
            name: "definition_seed_markers",
            schema: "education",
            newName: "seed_markers",
            newSchema: "education");

        migrationBuilder.AddColumn<Guid>(
            name: "GradeId",
            schema: "education",
            table: "branch_offerings",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "GradeSubjectId",
            schema: "education",
            table: "branch_offerings",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ProgramId",
            schema: "education",
            table: "branch_offerings",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "StageId",
            schema: "education",
            table: "branch_offerings",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SubjectId",
            schema: "education",
            table: "branch_offerings",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql("""
            -- Q3: one typed column per kind, filled from DefinitionId; DefinitionId becomes a stored generated column.
            UPDATE education.branch_offerings SET
                "StageId" = CASE WHEN "Kind" = 0 THEN "DefinitionId" END,
                "GradeId" = CASE WHEN "Kind" = 1 THEN "DefinitionId" END,
                "SubjectId" = CASE WHEN "Kind" = 2 THEN "DefinitionId" END,
                "ProgramId" = CASE WHEN "Kind" = 3 THEN "DefinitionId" END,
                "GradeSubjectId" = CASE WHEN "Kind" = 4 THEN "DefinitionId" END;
            ALTER TABLE education.branch_offerings DROP COLUMN "DefinitionId";
            ALTER TABLE education.branch_offerings ADD COLUMN "DefinitionId" uuid NOT NULL
                GENERATED ALWAYS AS (coalesce("StageId", "GradeId", "SubjectId", "ProgramId", "GradeSubjectId")) STORED;
            CREATE INDEX "IX_branch_offerings_Kind_DefinitionId" ON education.branch_offerings ("Kind", "DefinitionId");
            CREATE UNIQUE INDEX ux_branch_offerings ON education.branch_offerings ("BranchId", "Kind", "DefinitionId", "AcademicYearId") NULLS NOT DISTINCT;
            """);

        migrationBuilder.AddPrimaryKey(
            name: "PK_seed_markers",
            schema: "education",
            table: "seed_markers",
            columns: new[] { "CompanyId", "Type", "Code" });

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
            name: "programs",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                ObjectivesAr = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                ObjectivesEn = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                EligibilityAr = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                EligibilityEn = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                DurationValue = table.Column<int>(type: "integer", nullable: true),
                DurationUnit = table.Column<short>(type: "smallint", nullable: true),
                Links = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_programs", x => x.Id);
                table.CheckConstraint("ck_programs_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_programs_duration", "(\"DurationValue\" IS NULL AND \"DurationUnit\" IS NULL) OR (\"DurationUnit\" IS NOT NULL AND \"DurationValue\" BETWEEN 1 AND 120 AND \"DurationUnit\" IN (0, 1, 2))");
                table.CheckConstraint("ck_programs_status", "\"Status\" IN (0, 1)");
            });

        migrationBuilder.CreateTable(
            name: "stages",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                AgeMinMonths = table.Column<int>(type: "integer", nullable: true),
                AgeMaxMonths = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_stages", x => x.Id);
                table.CheckConstraint("ck_stages_age", "(\"AgeMinMonths\" IS NULL OR \"AgeMinMonths\" BETWEEN 0 AND 360) AND (\"AgeMaxMonths\" IS NULL OR \"AgeMaxMonths\" BETWEEN 0 AND 360) AND (\"AgeMinMonths\" IS NULL OR \"AgeMaxMonths\" IS NULL OR \"AgeMinMonths\" <= \"AgeMaxMonths\")");
                table.CheckConstraint("ck_stages_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_stages_status", "\"Status\" IN (0, 1)");
            });

        migrationBuilder.CreateTable(
            name: "subjects",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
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
                table.PrimaryKey("PK_subjects", x => x.Id);
                table.CheckConstraint("ck_subjects_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_subjects_status", "\"Status\" IN (0, 1)");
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

        migrationBuilder.CreateTable(
            name: "program_specializations",
            schema: "education",
            columns: table => new
            {
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                SpecializationId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_program_specializations", x => new { x.ProgramId, x.SpecializationId });
                table.ForeignKey(
                    name: "FK_program_specializations_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "grades",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                StageId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_grades", x => x.Id);
                table.CheckConstraint("ck_grades_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_grades_status", "\"Status\" IN (0, 1)");
                table.ForeignKey(
                    name: "FK_grades_stages_StageId",
                    column: x => x.StageId,
                    principalSchema: "education",
                    principalTable: "stages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "program_stages",
            schema: "education",
            columns: table => new
            {
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                StageId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_program_stages", x => new { x.ProgramId, x.StageId });
                table.ForeignKey(
                    name: "FK_program_stages_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_program_stages_stages_StageId",
                    column: x => x.StageId,
                    principalSchema: "education",
                    principalTable: "stages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "program_subjects",
            schema: "education",
            columns: table => new
            {
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_program_subjects", x => new { x.ProgramId, x.SubjectId });
                table.ForeignKey(
                    name: "FK_program_subjects_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_program_subjects_subjects_SubjectId",
                    column: x => x.SubjectId,
                    principalSchema: "education",
                    principalTable: "subjects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "program_grades",
            schema: "education",
            columns: table => new
            {
                ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                GradeId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_program_grades", x => new { x.ProgramId, x.GradeId });
                table.ForeignKey(
                    name: "FK_program_grades_grades_GradeId",
                    column: x => x.GradeId,
                    principalSchema: "education",
                    principalTable: "grades",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_program_grades_programs_ProgramId",
                    column: x => x.ProgramId,
                    principalSchema: "education",
                    principalTable: "programs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.Sql("""
            -- Copy every definition into its own table, keeping its id, so every reference stays valid.
            INSERT INTO education.stages ("Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy", "AgeMinMonths", "AgeMaxMonths")
            SELECT "Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy",
                   ("Attributes"->>'ageMinMonths')::int, ("Attributes"->>'ageMaxMonths')::int
            FROM education.definitions WHERE "Type" = 'education.stage';

            INSERT INTO education.grades ("Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy", "StageId")
            SELECT "Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy", "ParentId"
            FROM education.definitions WHERE "Type" = 'education.grade';

            INSERT INTO education.subjects ("Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy")
            SELECT "Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy"
            FROM education.definitions WHERE "Type" = 'education.subject';

            INSERT INTO education.programs ("Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy",
                "ObjectivesAr", "ObjectivesEn", "EligibilityAr", "EligibilityEn", "DurationValue", "DurationUnit", "Links")
            SELECT "Id", "CompanyId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "Sequence", "Status", "CreatedAt", "CreatedBy",
                   "Attributes"->'objectives'->>'ar', "Attributes"->'objectives'->>'en',
                   "Attributes"->'eligibility'->>'ar', "Attributes"->'eligibility'->>'en',
                   ("Attributes"->'duration'->>'value')::int,
                   CASE "Attributes"->'duration'->>'unit' WHEN 'Weeks' THEN 0 WHEN 'Months' THEN 1 WHEN 'Years' THEN 2 END,
                   "Links"
            FROM education.definitions WHERE "Type" = 'education.program';

            INSERT INTO education.program_stages ("ProgramId", "StageId")
            SELECT "SourceId", "TargetId" FROM education.definition_links WHERE "SourceType" = 'education.program' AND "Name" = 'stages';
            INSERT INTO education.program_grades ("ProgramId", "GradeId")
            SELECT "SourceId", "TargetId" FROM education.definition_links WHERE "SourceType" = 'education.program' AND "Name" = 'grades';
            INSERT INTO education.program_subjects ("ProgramId", "SubjectId")
            SELECT "SourceId", "TargetId" FROM education.definition_links WHERE "SourceType" = 'education.program' AND "Name" = 'subjects';
            INSERT INTO education.program_domains ("ProgramId", "DomainId")
            SELECT "SourceId", "TargetId" FROM education.definition_links WHERE "SourceType" = 'education.program' AND "Name" = 'domains';
            INSERT INTO education.program_specializations ("ProgramId", "SpecializationId")
            SELECT "SourceId", "TargetId" FROM education.definition_links WHERE "SourceType" = 'education.program' AND "Name" = 'specializations';
            INSERT INTO education.group_domains ("GroupId", "DomainId")
            SELECT "SourceId", "TargetId" FROM education.definition_links WHERE "SourceType" = 'education.group' AND "Name" = 'domains';
            """);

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

        migrationBuilder.AddCheckConstraint(
            name: "ck_branch_offerings_target",
            schema: "education",
            table: "branch_offerings",
            sql: "(\"Kind\" = 0 AND \"StageId\" IS NOT NULL AND num_nonnulls(\"GradeId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 1 AND \"GradeId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"SubjectId\", \"ProgramId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 2 AND \"SubjectId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"ProgramId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 3 AND \"ProgramId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"SubjectId\", \"GradeSubjectId\") = 0) OR (\"Kind\" = 4 AND \"GradeSubjectId\" IS NOT NULL AND num_nonnulls(\"StageId\", \"GradeId\", \"SubjectId\", \"ProgramId\") = 0)");

        migrationBuilder.CreateIndex(
            name: "ix_grades_stage_sequence",
            schema: "education",
            table: "grades",
            columns: new[] { "StageId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "ux_grades_code",
            schema: "education",
            table: "grades",
            columns: new[] { "CompanyId", "Code" },
            unique: true);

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

        migrationBuilder.CreateIndex(
            name: "IX_program_grades_GradeId",
            schema: "education",
            table: "program_grades",
            column: "GradeId");

        migrationBuilder.CreateIndex(
            name: "IX_program_specializations_SpecializationId",
            schema: "education",
            table: "program_specializations",
            column: "SpecializationId");

        migrationBuilder.CreateIndex(
            name: "IX_program_stages_StageId",
            schema: "education",
            table: "program_stages",
            column: "StageId");

        migrationBuilder.CreateIndex(
            name: "IX_program_subjects_SubjectId",
            schema: "education",
            table: "program_subjects",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "ux_programs_code",
            schema: "education",
            table: "programs",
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
            name: "ux_subjects_code",
            schema: "education",
            table: "subjects",
            columns: new[] { "CompanyId", "Code" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_branch_offerings_grade_subjects_GradeSubjectId",
            schema: "education",
            table: "branch_offerings",
            column: "GradeSubjectId",
            principalSchema: "education",
            principalTable: "grade_subjects",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_branch_offerings_grades_GradeId",
            schema: "education",
            table: "branch_offerings",
            column: "GradeId",
            principalSchema: "education",
            principalTable: "grades",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_branch_offerings_programs_ProgramId",
            schema: "education",
            table: "branch_offerings",
            column: "ProgramId",
            principalSchema: "education",
            principalTable: "programs",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_branch_offerings_stages_StageId",
            schema: "education",
            table: "branch_offerings",
            column: "StageId",
            principalSchema: "education",
            principalTable: "stages",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_branch_offerings_subjects_SubjectId",
            schema: "education",
            table: "branch_offerings",
            column: "SubjectId",
            principalSchema: "education",
            principalTable: "subjects",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_grade_subjects_grades_GradeId",
            schema: "education",
            table: "grade_subjects",
            column: "GradeId",
            principalSchema: "education",
            principalTable: "grades",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_grade_subjects_programs_ProgramId",
            schema: "education",
            table: "grade_subjects",
            column: "ProgramId",
            principalSchema: "education",
            principalTable: "programs",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_grade_subjects_subjects_SubjectId",
            schema: "education",
            table: "grade_subjects",
            column: "SubjectId",
            principalSchema: "education",
            principalTable: "subjects",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_groups_grades_GradeId",
            schema: "education",
            table: "groups",
            column: "GradeId",
            principalSchema: "education",
            principalTable: "grades",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_groups_programs_ProgramId",
            schema: "education",
            table: "groups",
            column: "ProgramId",
            principalSchema: "education",
            principalTable: "programs",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_groups_stages_StageId",
            schema: "education",
            table: "groups",
            column: "StageId",
            principalSchema: "education",
            principalTable: "stages",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql("""
            -- Names are unique per company (and stage, for grades), compared case-insensitively.
            CREATE UNIQUE INDEX ux_stages_name_ar ON education.stages ("CompanyId", lower("NameAr"));
            CREATE UNIQUE INDEX ux_stages_name_en ON education.stages ("CompanyId", lower("NameEn"));
            CREATE UNIQUE INDEX ux_grades_name_ar ON education.grades ("CompanyId", "StageId", lower("NameAr"));
            CREATE UNIQUE INDEX ux_grades_name_en ON education.grades ("CompanyId", "StageId", lower("NameEn"));
            CREATE UNIQUE INDEX ux_subjects_name_ar ON education.subjects ("CompanyId", lower("NameAr"));
            CREATE UNIQUE INDEX ux_subjects_name_en ON education.subjects ("CompanyId", lower("NameEn"));
            CREATE UNIQUE INDEX ux_programs_name_ar ON education.programs ("CompanyId", lower("NameAr"));
            CREATE UNIQUE INDEX ux_programs_name_en ON education.programs ("CompanyId", lower("NameEn"));

            -- Q4: earlier History entries of these definitions follow them to their new entity names.
            UPDATE shared.audit_logs a SET entity_name = CASE d."Type"
                    WHEN 'education.stage' THEN 'Stage' WHEN 'education.grade' THEN 'Grade'
                    WHEN 'education.subject' THEN 'Subject' WHEN 'education.program' THEN 'Program' END
            FROM education.definitions d
            WHERE a.entity_name = 'ReferenceDefinition' AND a.module = 'education' AND a.entity_id = d."Id"::text
              AND d."Type" IN ('education.stage', 'education.grade', 'education.subject', 'education.program');
            """);

        migrationBuilder.DropTable(
            name: "definition_links",
            schema: "education");

        migrationBuilder.DropTable(
            name: "definition_revisions",
            schema: "education");

        migrationBuilder.DropTable(
            name: "definitions",
            schema: "education");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_branch_offerings_grade_subjects_GradeSubjectId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropForeignKey(
            name: "FK_branch_offerings_grades_GradeId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropForeignKey(
            name: "FK_branch_offerings_programs_ProgramId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropForeignKey(
            name: "FK_branch_offerings_stages_StageId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropForeignKey(
            name: "FK_branch_offerings_subjects_SubjectId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropForeignKey(
            name: "FK_grade_subjects_grades_GradeId",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropForeignKey(
            name: "FK_grade_subjects_programs_ProgramId",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropForeignKey(
            name: "FK_grade_subjects_subjects_SubjectId",
            schema: "education",
            table: "grade_subjects");

        migrationBuilder.DropForeignKey(
            name: "FK_groups_grades_GradeId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropForeignKey(
            name: "FK_groups_programs_ProgramId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropForeignKey(
            name: "FK_groups_stages_StageId",
            schema: "education",
            table: "groups");

        migrationBuilder.DropIndex(
            name: "IX_branch_offerings_GradeId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropIndex(
            name: "IX_branch_offerings_GradeSubjectId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropIndex(
            name: "IX_branch_offerings_ProgramId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropIndex(
            name: "IX_branch_offerings_StageId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropIndex(
            name: "IX_branch_offerings_SubjectId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropCheckConstraint(
            name: "ck_branch_offerings_target",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropPrimaryKey(
            name: "PK_seed_markers",
            schema: "education",
            table: "seed_markers");

        migrationBuilder.RenameTable(
            name: "seed_markers",
            schema: "education",
            newName: "definition_seed_markers",
            newSchema: "education");

        migrationBuilder.Sql("""
            ALTER TABLE education.branch_offerings DROP COLUMN "DefinitionId";
            ALTER TABLE education.branch_offerings ADD COLUMN "DefinitionId" uuid;
            UPDATE education.branch_offerings SET "DefinitionId" = coalesce("StageId", "GradeId", "SubjectId", "ProgramId", "GradeSubjectId");
            ALTER TABLE education.branch_offerings ALTER COLUMN "DefinitionId" SET NOT NULL;
            CREATE INDEX "IX_branch_offerings_Kind_DefinitionId" ON education.branch_offerings ("Kind", "DefinitionId");
            CREATE UNIQUE INDEX ux_branch_offerings ON education.branch_offerings ("BranchId", "Kind", "DefinitionId", "AcademicYearId") NULLS NOT DISTINCT;
            """);

        migrationBuilder.AddPrimaryKey(
            name: "PK_definition_seed_markers",
            schema: "education",
            table: "definition_seed_markers",
            columns: new[] { "CompanyId", "Type", "Code" });

        migrationBuilder.CreateTable(
            name: "definition_links",
            schema: "education",
            columns: table => new
            {
                SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                TargetType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definition_links", x => new { x.SourceId, x.Name, x.TargetId });
            });

        migrationBuilder.CreateTable(
            name: "definitions",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Attributes = table.Column<string>(type: "jsonb", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Links = table.Column<string>(type: "jsonb", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                Revision = table.Column<int>(type: "integer", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                Type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definitions", x => x.Id);
                table.CheckConstraint("ck_definitions_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_definitions_status", "\"Status\" IN (0, 1)");
                table.ForeignKey(
                    name: "FK_definitions_definitions_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "education",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "definition_revisions",
            schema: "education",
            columns: table => new
            {
                DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                ChangeNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Content = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definition_revisions", x => new { x.DefinitionId, x.Revision });
                table.ForeignKey(
                    name: "FK_definition_revisions_definitions_DefinitionId",
                    column: x => x.DefinitionId,
                    principalSchema: "education",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_definition_links_target",
            schema: "education",
            table: "definition_links",
            column: "TargetId");

        migrationBuilder.CreateIndex(
            name: "ix_definitions_attributes",
            schema: "education",
            table: "definitions",
            column: "Attributes")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "ix_definitions_parent",
            schema: "education",
            table: "definitions",
            columns: new[] { "CompanyId", "Type", "ParentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "ix_definitions_parent_id",
            schema: "education",
            table: "definitions",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "ux_definitions_code",
            schema: "education",
            table: "definitions",
            columns: new[] { "CompanyId", "Type", "Code" },
            unique: true);

        migrationBuilder.Sql("""
            INSERT INTO education.definitions ("Id", "CompanyId", "Type", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "ParentId", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt", "CreatedBy")
            SELECT "Id", "CompanyId", 'education.stage', "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", NULL::uuid, "Sequence", "Status",
                   jsonb_strip_nulls(jsonb_build_object('ageMinMonths', "AgeMinMonths", 'ageMaxMonths', "AgeMaxMonths")), '{}'::jsonb, 1, "CreatedAt", "CreatedBy"
            FROM education.stages
            UNION ALL
            SELECT "Id", "CompanyId", 'education.subject', "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", NULL::uuid, "Sequence", "Status", '{}'::jsonb, '{}'::jsonb, 1, "CreatedAt", "CreatedBy"
            FROM education.subjects
            UNION ALL
            SELECT "Id", "CompanyId", 'education.program', "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", NULL::uuid, "Sequence", "Status",
                   jsonb_strip_nulls(jsonb_build_object(
                       'objectives', nullif(jsonb_strip_nulls(jsonb_build_object('ar', "ObjectivesAr", 'en', "ObjectivesEn")), '{}'),
                       'eligibility', nullif(jsonb_strip_nulls(jsonb_build_object('ar', "EligibilityAr", 'en', "EligibilityEn")), '{}'),
                       'duration', CASE WHEN "DurationValue" IS NOT NULL THEN jsonb_build_object('value', "DurationValue",
                           'unit', CASE "DurationUnit" WHEN 0 THEN 'Weeks' WHEN 1 THEN 'Months' ELSE 'Years' END) END)),
                   "Links", 1, "CreatedAt", "CreatedBy"
            FROM education.programs;
            INSERT INTO education.definitions ("Id", "CompanyId", "Type", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "ParentId", "Sequence", "Status", "Attributes", "Links", "Revision", "CreatedAt", "CreatedBy")
            SELECT "Id", "CompanyId", 'education.grade', "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "StageId", "Sequence", "Status", '{}', '{}', 1, "CreatedAt", "CreatedBy"
            FROM education.grades;

            INSERT INTO education.definition_links ("SourceId", "Name", "TargetId", "SourceType", "TargetType")
            SELECT "ProgramId", 'stages', "StageId", 'education.program', 'education.stage' FROM education.program_stages
            UNION ALL SELECT "ProgramId", 'grades', "GradeId", 'education.program', 'education.grade' FROM education.program_grades
            UNION ALL SELECT "ProgramId", 'subjects', "SubjectId", 'education.program', 'education.subject' FROM education.program_subjects
            UNION ALL SELECT "ProgramId", 'domains', "DomainId", 'education.program', 'catalog.domain' FROM education.program_domains
            UNION ALL SELECT "ProgramId", 'specializations', "SpecializationId", 'education.program', 'catalog.specialization' FROM education.program_specializations
            UNION ALL SELECT "GroupId", 'domains', "DomainId", 'education.group', 'catalog.domain' FROM education.group_domains;

            UPDATE shared.audit_logs SET entity_name = 'ReferenceDefinition'
            WHERE module = 'education' AND entity_name IN ('Stage', 'Grade', 'Subject', 'Program');
            """);

        migrationBuilder.DropTable(
            name: "group_domains",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_domains",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_grades",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_specializations",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_stages",
            schema: "education");

        migrationBuilder.DropTable(
            name: "program_subjects",
            schema: "education");

        migrationBuilder.DropTable(
            name: "grades",
            schema: "education");

        migrationBuilder.DropTable(
            name: "programs",
            schema: "education");

        migrationBuilder.DropTable(
            name: "subjects",
            schema: "education");

        migrationBuilder.DropTable(
            name: "stages",
            schema: "education");

        migrationBuilder.DropColumn(
            name: "GradeId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropColumn(
            name: "GradeSubjectId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropColumn(
            name: "ProgramId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropColumn(
            name: "StageId",
            schema: "education",
            table: "branch_offerings");

        migrationBuilder.DropColumn(
            name: "SubjectId",
            schema: "education",
            table: "branch_offerings");
    }
}
