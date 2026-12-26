using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226021336_ReviewFixes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsByItself",
            schema: "diagnosis",
            table: "section_items",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        // What an item with a place was before its checklist is not known; those without one can only have come by themselves.
        migrationBuilder.Sql("""
            UPDATE diagnosis.section_items i SET "IsByItself" = true
            WHERE NOT EXISTS (SELECT 1 FROM diagnosis.section_item_places p WHERE p."SectionItemId" = i."Id");
            """);

        migrationBuilder.CreateIndex(
            name: "IX_re_diagnosis_due_dates_DueOn",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates",
            column: "DueOn",
            filter: "\"DueOn\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_medical_diagnoses_ReportExpectedOn",
            schema: "diagnosis",
            table: "medical_diagnoses",
            column: "ReportExpectedOn",
            filter: "\"ReportExpectedOn\" IS NOT NULL AND \"State\" = 'Current'");

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_ReviewDate",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "ReviewDate",
            filter: "\"ReviewDate\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_StudentId_ApprovedAt",
            schema: "diagnosis",
            table: "educational_diagnoses",
            columns: new[] { "StudentId", "ApprovedAt" },
            filter: "\"State\" = 'Approved'");

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_StudentId_StartedAt",
            schema: "diagnosis",
            table: "educational_diagnoses",
            columns: new[] { "StudentId", "StartedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_re_diagnosis_due_dates_DueOn",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates");

        migrationBuilder.DropIndex(
            name: "IX_medical_diagnoses_ReportExpectedOn",
            schema: "diagnosis",
            table: "medical_diagnoses");

        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_ReviewDate",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_StudentId_ApprovedAt",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_StudentId_StartedAt",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "IsByItself",
            schema: "diagnosis",
            table: "section_items");
    }
}
