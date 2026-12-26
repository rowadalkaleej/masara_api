using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226090342_ClearedReDiagnosisDueDate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "ClearedDueOn",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ClearedForDiagnosisId",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_re_diagnosis_due_dates_ClearedForDiagnosisId",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates",
            column: "ClearedForDiagnosisId");

        migrationBuilder.AddForeignKey(
            name: "FK_re_diagnosis_due_dates_educational_diagnoses_ClearedForDiag~",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates",
            column: "ClearedForDiagnosisId",
            principalSchema: "diagnosis",
            principalTable: "educational_diagnoses",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_re_diagnosis_due_dates_educational_diagnoses_ClearedForDiag~",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates");

        migrationBuilder.DropIndex(
            name: "IX_re_diagnosis_due_dates_ClearedForDiagnosisId",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates");

        migrationBuilder.DropColumn(
            name: "ClearedDueOn",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates");

        migrationBuilder.DropColumn(
            name: "ClearedForDiagnosisId",
            schema: "diagnosis",
            table: "re_diagnosis_due_dates");
    }
}
