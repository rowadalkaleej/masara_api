using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225174901_MedicalFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "ReportExpectedOn",
            schema: "diagnosis",
            table: "medical_diagnoses",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ReportNotRequired",
            schema: "diagnosis",
            table: "medical_diagnoses",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "medical_files",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MedicalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                AttachedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AttachedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_medical_files", x => x.Id);
                table.ForeignKey(
                    name: "FK_medical_files_medical_diagnoses_MedicalDiagnosisId",
                    column: x => x.MedicalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "medical_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "report_reminders",
            schema: "diagnosis",
            columns: table => new
            {
                MedicalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                ExpectedOn = table.Column<DateOnly>(type: "date", nullable: false),
                RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_report_reminders", x => new { x.MedicalDiagnosisId, x.ExpectedOn });
                table.ForeignKey(
                    name: "FK_report_reminders_medical_diagnoses_MedicalDiagnosisId",
                    column: x => x.MedicalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "medical_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "medical_file_openings",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MedicalFileId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_medical_file_openings", x => x.Id);
                table.ForeignKey(
                    name: "FK_medical_file_openings_medical_files_MedicalFileId",
                    column: x => x.MedicalFileId,
                    principalSchema: "diagnosis",
                    principalTable: "medical_files",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_medical_file_openings_MedicalFileId_OpenedAt",
            schema: "diagnosis",
            table: "medical_file_openings",
            columns: new[] { "MedicalFileId", "OpenedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_medical_files_MedicalDiagnosisId",
            schema: "diagnosis",
            table: "medical_files",
            column: "MedicalDiagnosisId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "medical_file_openings",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "report_reminders",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "medical_files",
            schema: "diagnosis");

        migrationBuilder.DropColumn(
            name: "ReportExpectedOn",
            schema: "diagnosis",
            table: "medical_diagnoses");

        migrationBuilder.DropColumn(
            name: "ReportNotRequired",
            schema: "diagnosis",
            table: "medical_diagnoses");
    }
}
