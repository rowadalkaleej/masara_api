using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Education.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261124101307_InitialEducation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "education");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:btree_gist", ",,")
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

        migrationBuilder.CreateTable(
            name: "academic_years",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_academic_years", x => x.Id);
                table.CheckConstraint("ck_academic_years_dates", "\"EndDate\" > \"StartDate\"");
            });

        migrationBuilder.CreateTable(
            name: "branch_offerings",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                UnavailableUntil = table.Column<DateOnly>(type: "date", nullable: true),
                NoteAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                NoteEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_branch_offerings", x => x.Id);
            });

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
            name: "definition_seed_markers",
            schema: "education",
            columns: table => new
            {
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SeededAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definition_seed_markers", x => new { x.CompanyId, x.Type, x.Code });
            });

        migrationBuilder.CreateTable(
            name: "definitions",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                Attributes = table.Column<string>(type: "jsonb", nullable: false),
                Links = table.Column<string>(type: "jsonb", nullable: false),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                Revision = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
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
            name: "facilities",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                FacilityTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                Capacity = table.Column<int>(type: "integer", nullable: false),
                Building = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Floor = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Room = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                AccessibilityFeatures = table.Column<int>(type: "integer", nullable: false),
                AccessibilityNotesAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                AccessibilityNotesEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                EquipmentAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                EquipmentEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Status = table.Column<short>(type: "smallint", nullable: false),
                UnavailableFrom = table.Column<DateOnly>(type: "date", nullable: true),
                UnavailableUntil = table.Column<DateOnly>(type: "date", nullable: true),
                UnavailableReasonAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                UnavailableReasonEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_facilities", x => x.Id);
                table.CheckConstraint("ck_facilities_capacity", "\"Capacity\" BETWEEN 1 AND 500");
                table.CheckConstraint("ck_facilities_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
            });

        migrationBuilder.CreateTable(
            name: "grade_subjects",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                GradeId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                Requirement = table.Column<short>(type: "smallint", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_grade_subjects", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "academic_terms",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: true),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                NameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_academic_terms", x => x.Id);
                table.CheckConstraint("ck_academic_terms_dates", "\"EndDate\" >= \"StartDate\"");
                table.ForeignKey(
                    name: "FK_academic_terms_academic_years_AcademicYearId",
                    column: x => x.AcademicYearId,
                    principalSchema: "education",
                    principalTable: "academic_years",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "branch_academic_years",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StartedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ClosedBy = table.Column<Guid>(type: "uuid", nullable: true),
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
            name: "definition_revisions",
            schema: "education",
            columns: table => new
            {
                DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                Content = table.Column<string>(type: "jsonb", nullable: false),
                ChangeNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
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

        migrationBuilder.CreateTable(
            name: "groups",
            schema: "education",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                AcademicYearId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                GroupTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                ProgramId = table.Column<Guid>(type: "uuid", nullable: true),
                StageId = table.Column<Guid>(type: "uuid", nullable: true),
                GradeId = table.Column<Guid>(type: "uuid", nullable: true),
                AgeMinMonths = table.Column<int>(type: "integer", nullable: true),
                AgeMaxMonths = table.Column<int>(type: "integer", nullable: true),
                Capacity = table.Column<int>(type: "integer", nullable: false),
                DefaultFacilityId = table.Column<Guid>(type: "uuid", nullable: true),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Domains = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_groups", x => x.Id);
                table.CheckConstraint("ck_groups_capacity", "\"Capacity\" BETWEEN 1 AND 100");
                table.CheckConstraint("ck_groups_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.ForeignKey(
                    name: "FK_groups_academic_years_AcademicYearId",
                    column: x => x.AcademicYearId,
                    principalSchema: "education",
                    principalTable: "academic_years",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_groups_facilities_DefaultFacilityId",
                    column: x => x.DefaultFacilityId,
                    principalSchema: "education",
                    principalTable: "facilities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_academic_terms_sequence",
            schema: "education",
            table: "academic_terms",
            columns: new[] { "AcademicYearId", "BranchId", "Sequence" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_academic_years_CompanyId_StartDate",
            schema: "education",
            table: "academic_years",
            columns: new[] { "CompanyId", "StartDate" });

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
            name: "IX_branch_offerings_Kind_DefinitionId",
            schema: "education",
            table: "branch_offerings",
            columns: new[] { "Kind", "DefinitionId" });

        migrationBuilder.CreateIndex(
            name: "ux_branch_offerings",
            schema: "education",
            table: "branch_offerings",
            columns: new[] { "BranchId", "Kind", "DefinitionId", "AcademicYearId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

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

        migrationBuilder.CreateIndex(
            name: "IX_facilities_BranchId_Code",
            schema: "education",
            table: "facilities",
            columns: new[] { "BranchId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_facilities_FacilityTypeId",
            schema: "education",
            table: "facilities",
            column: "FacilityTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_facilities_Status_UnavailableUntil",
            schema: "education",
            table: "facilities",
            columns: new[] { "Status", "UnavailableUntil" });

        migrationBuilder.CreateIndex(
            name: "IX_grade_subjects_ProgramId",
            schema: "education",
            table: "grade_subjects",
            column: "ProgramId");

        migrationBuilder.CreateIndex(
            name: "IX_grade_subjects_SubjectId",
            schema: "education",
            table: "grade_subjects",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "ux_grade_subjects",
            schema: "education",
            table: "grade_subjects",
            columns: new[] { "GradeId", "SubjectId", "ProgramId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_groups_AcademicYearId",
            schema: "education",
            table: "groups",
            column: "AcademicYearId");

        migrationBuilder.CreateIndex(
            name: "IX_groups_BranchId_AcademicYearId_Code",
            schema: "education",
            table: "groups",
            columns: new[] { "BranchId", "AcademicYearId", "Code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_groups_BranchId_AcademicYearId_Status",
            schema: "education",
            table: "groups",
            columns: new[] { "BranchId", "AcademicYearId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_groups_DefaultFacilityId",
            schema: "education",
            table: "groups",
            column: "DefaultFacilityId");

        migrationBuilder.CreateIndex(
            name: "IX_groups_GradeId",
            schema: "education",
            table: "groups",
            column: "GradeId");

        migrationBuilder.CreateIndex(
            name: "IX_groups_GroupTypeId",
            schema: "education",
            table: "groups",
            column: "GroupTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_groups_ProgramId",
            schema: "education",
            table: "groups",
            column: "ProgramId");

        migrationBuilder.CreateIndex(
            name: "IX_groups_StageId",
            schema: "education",
            table: "groups",
            column: "StageId");


        // Search over large lists (skills): trigram indexes on both names.
        migrationBuilder.Sql("CREATE INDEX ix_definitions_names_trgm ON education.definitions USING gin (\"NameAr\" gin_trgm_ops, \"NameEn\" gin_trgm_ops);");

        // FR-EDU-011: regular terms of one calendar (the company set, or one branch's own set) never overlap.
        migrationBuilder.Sql(
            "ALTER TABLE education.academic_terms ADD CONSTRAINT ex_terms_no_overlap EXCLUDE USING gist (" +
            "\"AcademicYearId\" WITH =, coalesce(\"BranchId\", '00000000-0000-0000-0000-000000000000'::uuid) WITH =, " +
            "daterange(\"StartDate\", \"EndDate\", '[]') WITH &&) WHERE (\"Kind\" = 0);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "academic_terms",
            schema: "education");

        migrationBuilder.DropTable(
            name: "branch_academic_years",
            schema: "education");

        migrationBuilder.DropTable(
            name: "branch_offerings",
            schema: "education");

        migrationBuilder.DropTable(
            name: "definition_links",
            schema: "education");

        migrationBuilder.DropTable(
            name: "definition_revisions",
            schema: "education");

        migrationBuilder.DropTable(
            name: "definition_seed_markers",
            schema: "education");

        migrationBuilder.DropTable(
            name: "grade_subjects",
            schema: "education");

        migrationBuilder.DropTable(
            name: "groups",
            schema: "education");

        migrationBuilder.DropTable(
            name: "definitions",
            schema: "education");

        migrationBuilder.DropTable(
            name: "academic_years",
            schema: "education");

        migrationBuilder.DropTable(
            name: "facilities",
            schema: "education");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,")
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
