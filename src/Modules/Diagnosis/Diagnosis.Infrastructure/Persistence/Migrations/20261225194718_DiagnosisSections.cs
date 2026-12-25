using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225194718_DiagnosisSections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_one_open",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CancelledAt",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CancelledBy",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "SubmittedAt",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "sections",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EducationalDiagnosisId = table.Column<Guid>(type: "uuid", nullable: false),
                DisciplineId = table.Column<Guid>(type: "uuid", nullable: false),
                DisciplineCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DisciplineNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DisciplineNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                PickedBy = table.Column<Guid>(type: "uuid", nullable: false),
                PickedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AssigneeId = table.Column<Guid>(type: "uuid", nullable: true),
                AssignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Observations = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                Strengths = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                Needs = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                IsNoteInternal = table.Column<bool>(type: "boolean", nullable: false),
                ReturnReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ReturnedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ReturnedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SignedBy = table.Column<Guid>(type: "uuid", nullable: true),
                SignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sections", x => x.Id);
                table.ForeignKey(
                    name: "FK_sections_educational_diagnoses_EducationalDiagnosisId",
                    column: x => x.EducationalDiagnosisId,
                    principalSchema: "diagnosis",
                    principalTable: "educational_diagnoses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "outside_reports",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                CentreName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReplacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outside_reports", x => x.Id);
                table.ForeignKey(
                    name: "FK_outside_reports_sections_SectionId",
                    column: x => x.SectionId,
                    principalSchema: "diagnosis",
                    principalTable: "sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "section_items",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false),
                SkillItemId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                UnitAr = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                UnitEn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                Target = table.Column<decimal>(type: "numeric", nullable: true),
                Direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                SkillAreaId = table.Column<Guid>(type: "uuid", nullable: false),
                SkillAreaCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SkillAreaNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                SkillAreaNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                AgeFromMonths = table.Column<int>(type: "integer", nullable: true),
                AgeToMonths = table.Column<int>(type: "integer", nullable: true),
                Rating = table.Column<int>(type: "integer", nullable: true),
                Value = table.Column<decimal>(type: "numeric", nullable: true),
                Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                IsNoteInternal = table.Column<bool>(type: "boolean", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RemovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_section_items", x => x.Id);
                table.ForeignKey(
                    name: "FK_section_items_sections_SectionId",
                    column: x => x.SectionId,
                    principalSchema: "diagnosis",
                    principalTable: "sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "section_tool_results",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false),
                ToolId = table.Column<Guid>(type: "uuid", nullable: false),
                ToolCode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                ToolNameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ToolNameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                AppliedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Scores = table.Column<string>(type: "jsonb", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RemovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_section_tool_results", x => x.Id);
                table.ForeignKey(
                    name: "FK_section_tool_results_sections_SectionId",
                    column: x => x.SectionId,
                    principalSchema: "diagnosis",
                    principalTable: "sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "outside_report_openings",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OutsideReportId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outside_report_openings", x => x.Id);
                table.ForeignKey(
                    name: "FK_outside_report_openings_outside_reports_OutsideReportId",
                    column: x => x.OutsideReportId,
                    principalSchema: "diagnosis",
                    principalTable: "outside_reports",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_one_open",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "StudentId",
            unique: true,
            filter: "\"State\" IN ('InProgress', 'Submitted')");

        migrationBuilder.CreateIndex(
            name: "IX_outside_report_openings_OutsideReportId",
            schema: "diagnosis",
            table: "outside_report_openings",
            column: "OutsideReportId");

        migrationBuilder.CreateIndex(
            name: "IX_outside_reports_one_current",
            schema: "diagnosis",
            table: "outside_reports",
            column: "SectionId",
            unique: true,
            filter: "\"ReplacedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_section_items_one_current",
            schema: "diagnosis",
            table: "section_items",
            columns: new[] { "SectionId", "SkillItemId" },
            unique: true,
            filter: "\"RemovedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_section_items_SkillAreaId",
            schema: "diagnosis",
            table: "section_items",
            column: "SkillAreaId");

        migrationBuilder.CreateIndex(
            name: "IX_section_items_SkillItemId",
            schema: "diagnosis",
            table: "section_items",
            column: "SkillItemId");

        migrationBuilder.CreateIndex(
            name: "IX_section_tool_results_SectionId",
            schema: "diagnosis",
            table: "section_tool_results",
            column: "SectionId");

        migrationBuilder.CreateIndex(
            name: "IX_section_tool_results_ToolId",
            schema: "diagnosis",
            table: "section_tool_results",
            column: "ToolId");

        migrationBuilder.CreateIndex(
            name: "IX_sections_AssigneeId",
            schema: "diagnosis",
            table: "sections",
            column: "AssigneeId");

        migrationBuilder.CreateIndex(
            name: "IX_sections_DisciplineId",
            schema: "diagnosis",
            table: "sections",
            column: "DisciplineId");

        migrationBuilder.CreateIndex(
            name: "IX_sections_EducationalDiagnosisId_DisciplineId",
            schema: "diagnosis",
            table: "sections",
            columns: new[] { "EducationalDiagnosisId", "DisciplineId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "outside_report_openings",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "section_items",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "section_tool_results",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "outside_reports",
            schema: "diagnosis");

        migrationBuilder.DropTable(
            name: "sections",
            schema: "diagnosis");

        migrationBuilder.DropIndex(
            name: "IX_educational_diagnoses_one_open",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CancelReason",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CancelledAt",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "CancelledBy",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.DropColumn(
            name: "SubmittedAt",
            schema: "diagnosis",
            table: "educational_diagnoses");

        migrationBuilder.CreateIndex(
            name: "IX_educational_diagnoses_one_open",
            schema: "diagnosis",
            table: "educational_diagnoses",
            column: "StudentId",
            unique: true,
            filter: "\"State\" = 'InProgress'");
    }
}
