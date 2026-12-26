using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226001641_ReDiagnosis : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "ReferralId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "PreviousDiagnosisId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "re_diagnosis_due_dates",
            schema: "diagnosis",
            columns: table => new
            {
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                SetBy = table.Column<Guid>(type: "uuid", nullable: false),
                SetAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_re_diagnosis_due_dates", x => x.StudentId);
            });

        migrationBuilder.CreateTable(
            name: "re_diagnosis_reminders",
            schema: "diagnosis",
            columns: table => new
            {
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_re_diagnosis_reminders", x => new { x.StudentId, x.DueOn });
                table.ForeignKey(
                    name: "FK_re_diagnosis_reminders_re_diagnosis_due_dates_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "diagnosis",
                    principalTable: "re_diagnosis_due_dates",
                    principalColumn: "StudentId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_PreviousDiagnosisId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "PreviousDiagnosisId");

        migrationBuilder.AddForeignKey(
            name: "FK_educational_diagnoses_educational_diagnoses_PreviousDiagnos~",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "PreviousDiagnosisId",
            principalSchema: "diagnosis",
            principalTable: "educational_diagnoses",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_educational_diagnoses_educational_diagnoses_PreviousDiagnos~",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropTable(
            name: "re_diagnosis_reminders",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "re_diagnosis_due_dates",
            schema: "diagnosis");

        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_PreviousDiagnosisId",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "PreviousDiagnosisId",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.AlterColumn<Guid>(
            name: "ReferralId",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
