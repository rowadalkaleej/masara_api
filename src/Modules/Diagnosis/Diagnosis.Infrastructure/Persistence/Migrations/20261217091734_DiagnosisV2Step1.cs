using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261217091734_DiagnosisV2Step1 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Diagnosis v2 step 1 (database.md §3, M1 and M5): the module starts empty (A1, A3). Every table of the old
        // diagnosis schema and the whole Catalog schema go, with their data; the migrations history keeps the old
        // rows, which no longer match any migration and are ignored.
        migrationBuilder.Sql("DROP SCHEMA IF EXISTS diagnosis CASCADE;");
        migrationBuilder.Sql("DROP SCHEMA IF EXISTS catalog CASCADE;");

        // Events of the removed modules still waiting in the shared outbox could no longer be read.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF to_regclass('shared.outbox_messages') IS NOT NULL THEN
                    DELETE FROM shared.outbox_messages
                    WHERE processed_utc IS NULL AND (type LIKE 'Diagnosis.Contracts.%' OR type LIKE 'Catalog.Contracts.%');
                END IF;
            END $$;
            """);

        migrationBuilder.EnsureSchema(
            name: "diagnosis");

        migrationBuilder.CreateSequence(
            name: "classification_code_seq",
            schema: "diagnosis");

        migrationBuilder.CreateTable(
            name: "diagnosis_categories",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                Level = table.Column<short>(type: "smallint", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_categories", x => x.Id);
                table.CheckConstraint("CK_diagnosis_categories_level", "\"Level\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_diagnosis_categories_diagnosis_categories_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "seed_markers",
            schema: "diagnosis",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_seed_markers", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "diagnoses",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ShortNameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ShortNameEn = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Abbreviation = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Nature = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ActivatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnoses", x => x.Id);
                table.CheckConstraint("CK_diagnoses_nature", "\"Nature\" IN ('Clinical', 'SchoolConcern')");
                table.CheckConstraint("CK_diagnoses_status", "\"Status\" IN ('Draft', 'Active', 'Inactive')");
                table.ForeignKey(
                    name: "FK_diagnoses_diagnosis_categories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnosis_categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "diagnosis_classifications",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                System = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SystemOther = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                StandardCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Version = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                OfficialName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                ReferenceUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_diagnosis_classifications", x => x.Id);
                table.CheckConstraint("CK_diagnosis_classifications_system", "\"System\" IN ('ICD10', 'ICD11', 'DSM5TR', 'Other')");
                table.CheckConstraint("CK_diagnosis_classifications_system_other", "\"System\" <> 'Other' OR \"SystemOther\" IS NOT NULL");
                table.CheckConstraint("CK_diagnosis_classifications_url", "\"ReferenceUrl\" IS NULL OR \"ReferenceUrl\" LIKE 'https://%'");
                table.ForeignKey(
                    name: "FK_diagnosis_classifications_diagnoses_DiagnosisId",
                    column: x => x.DiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_CategoryId_Sequence",
            schema: "diagnosis",
            table: "diagnoses",
            columns: new[] { "CategoryId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_Code",
            schema: "diagnosis",
            table: "diagnoses",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_NameAr",
            schema: "diagnosis",
            table: "diagnoses",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_NameEn",
            schema: "diagnosis",
            table: "diagnoses",
            column: "NameEn",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnoses_Status",
            schema: "diagnosis",
            table: "diagnoses",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_categories_Code",
            schema: "diagnosis",
            table: "diagnosis_categories",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_categories_ParentId_NameAr",
            schema: "diagnosis",
            table: "diagnosis_categories",
            columns: new[] { "ParentId", "NameAr" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_categories_ParentId_NameEn",
            schema: "diagnosis",
            table: "diagnosis_categories",
            columns: new[] { "ParentId", "NameEn" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_categories_ParentId_Sequence",
            schema: "diagnosis",
            table: "diagnosis_categories",
            columns: new[] { "ParentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_classifications_Code",
            schema: "diagnosis",
            table: "diagnosis_classifications",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_diagnosis_classifications_DiagnosisId_System_StandardCode",
            schema: "diagnosis",
            table: "diagnosis_classifications",
            columns: new[] { "DiagnosisId", "System", "StandardCode" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "diagnosis_classifications",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "seed_markers",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnoses",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "diagnosis_categories",
            schema: "diagnosis");

        migrationBuilder.DropSequence(
            name: "classification_code_seq",
            schema: "diagnosis");
    }
}
