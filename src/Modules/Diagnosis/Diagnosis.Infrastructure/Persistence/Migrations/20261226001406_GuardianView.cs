using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226001406_GuardianView : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "hidden_parts",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MedicalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: true),
                MedicalFileId = table.Column<Guid>(type: "uuid", nullable: true),
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: true),
                SectionId = table.Column<Guid>(type: "uuid", nullable: true),
                HiddenBy = table.Column<Guid>(type: "uuid", nullable: false),
                HiddenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ShownBy = table.Column<Guid>(type: "uuid", nullable: true),
                ShownAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_hidden_parts", x => x.Id);
                table.CheckConstraint("CK_hidden_parts_one_part", "num_nonnulls(\"MedicalDiagnosisId\", \"MedicalFileId\", \"EducationalDiagnosisId\", \"SectionId\") = 1");
                table.ForeignKey(
                    name: "FK_hidden_parts_educational_diagnoses_EducationalDiagnosisId",
                    column: x => x.EducationalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "educational_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_hidden_parts_medical_diagnoses_MedicalDiagnosisId",
                    column: x => x.MedicalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "medical_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_hidden_parts_medical_files_MedicalFileId",
                    column: x => x.MedicalFileId,
                    principalSchema: "diagnosis",
                    principalTable: "medical_files",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_hidden_parts_sections_SectionId",
                    column: x => x.SectionId,
                    principalSchema: "diagnosis",
                    principalTable: "sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "parent_items_requests",
            schema: "diagnosis",
            columns: table => new
            {
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                ChosenBy = table.Column<Guid>(type: "uuid", nullable: false),
                ChosenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_parent_items_requests", x => x.EducationalDiagnosisId);
                table.ForeignKey(
                    name: "FK_parent_items_requests_educational_diagnoses_EducationalDiag~",
                    column: x => x.EducationalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "educational_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "parent_items",
            schema: "diagnosis",
            columns: table => new
            {
                SectionItemId = table.Column<Guid>(type: "uuid", nullable: false),
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                IsChosen = table.Column<bool>(type: "boolean", nullable: false),
                Rating = table.Column<int>(type: "integer", nullable: true),
                Value = table.Column<decimal>(type: "numeric", nullable: true),
                YesNo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                AnsweredBy = table.Column<Guid>(type: "uuid", nullable: true),
                AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_parent_items", x => x.SectionItemId);
                table.ForeignKey(
                    name: "FK_parent_items_parent_items_requests_EducationalDiagnosisId",
                    column: x => x.EducationalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "parent_items_requests",
                    principalColumn: "EducationalDiagnosisId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_parent_items_section_items_SectionItemId",
                    column: x => x.SectionItemId,
                    principalSchema: "diagnosis",
                    principalTable: "section_items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_hidden_parts_EducationalDiagnosisId",
            schema: "diagnosis",
            table: "hidden_parts",
            column: "EducationalDiagnosisId",
            unique: true,
            filter: "\"ShownAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_hidden_parts_MedicalDiagnosisId",
            schema: "diagnosis",
            table: "hidden_parts",
            column: "MedicalDiagnosisId",
            unique: true,
            filter: "\"ShownAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_hidden_parts_MedicalFileId",
            schema: "diagnosis",
            table: "hidden_parts",
            column: "MedicalFileId",
            unique: true,
            filter: "\"ShownAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_hidden_parts_SectionId",
            schema: "diagnosis",
            table: "hidden_parts",
            column: "SectionId",
            unique: true,
            filter: "\"ShownAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_parent_items_EducationalDiagnosisId",
            schema: "diagnosis",
            table: "parent_items",
            column: "EducationalDiagnosisId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "hidden_parts",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "parent_items",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "parent_items_requests",
            schema: "diagnosis");
    }
}
