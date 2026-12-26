using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225223322_Approval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ApprovedAgeInMonths",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ApprovedAt",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ApprovedBy",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CategoryCode",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CategoryId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CategoryNameAr",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CategoryNameEn",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Degree",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Outcome",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Recommendations",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(8000)",
            maxLength: 8000,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ReviewDate",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "date",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "item_decisions",
            schema: "diagnosis",
            columns: table => new
            {
                SectionItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Priority = table.Column<int>(type: "integer", nullable: true),
                Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                IsNoteInternal = table.Column<bool>(type: "boolean", nullable: false),
                ConfirmedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_item_decisions", x => x.SectionItemId);
                table.ForeignKey(
                    name: "FK_item_decisions_section_items_SectionItemId",
                    column: x => x.SectionItemId,
                    principalSchema: "diagnosis",
                    principalTable: "section_items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "review_reminders",
            schema: "diagnosis",
            columns: table => new
            {
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_review_reminders", x => x.EducationalDiagnosisId);
                table.ForeignKey(
                    name: "FK_review_reminders_educational_diagnoses_EducationalDiagnosis~",
                    column: x => x.EducationalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "educational_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_CategoryId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "CategoryId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "item_decisions",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "review_reminders",
            schema: "diagnosis");

        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_CategoryId",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "ApprovedAgeInMonths",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "ApprovedAt",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "ApprovedBy",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CategoryCode",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CategoryId",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CategoryNameAr",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CategoryNameEn",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "Degree",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "Outcome",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "Recommendations",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "ReviewDate",
            schema: "diagnosis",
            table: "educational_diagnoses");
    }
}
