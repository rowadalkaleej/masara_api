using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225170526_MedicalDiagnoses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "medical_diagnoses",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                DiagnosisCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DiagnosisNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DiagnosisNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                CategoryCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                CategoryNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CategoryNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                SubtypeCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                SubtypeNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                SubtypeNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                ReportCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                DiagnosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                BodyType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                BodyName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ProfessionalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ReportNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ReportDate = table.Column<DateOnly>(type: "date", nullable: true),
                Recommendations = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                Notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                EnteredBy = table.Column<Guid>(type: "uuid", nullable: false),
                EnteredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                NoLongerAppliesBy = table.Column<Guid>(type: "uuid", nullable: true),
                NoLongerAppliesAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_medical_diagnoses", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "student_facts",
            schema: "diagnosis",
            columns: table => new
            {
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                NoorCategory = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                DisabilityCardNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                DisabilityCardExpiry = table.Column<DateOnly>(type: "date", nullable: true),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_student_facts", x => x.StudentId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_medical_diagnoses_CategoryId",
            schema: "diagnosis",
            table: "medical_diagnoses",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_medical_diagnoses_DiagnosisId",
            schema: "diagnosis",
            table: "medical_diagnoses",
            column: "DiagnosisId");

        migrationBuilder.CreateIndex(
            name: "IX_medical_diagnoses_StudentId_EnteredAt",
            schema: "diagnosis",
            table: "medical_diagnoses",
            columns: new[] { "StudentId", "EnteredAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "medical_diagnoses",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "student_facts",
            schema: "diagnosis");
    }
}
