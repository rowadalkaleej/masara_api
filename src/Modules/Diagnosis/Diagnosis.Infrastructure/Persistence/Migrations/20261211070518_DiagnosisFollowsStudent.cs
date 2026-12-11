using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261211070518_DiagnosisFollowsStudent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "CurrentBranchId",
            schema: "diagnosis",
            table: "student_diagnoses",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        // Existing records start in the branch they were recorded in; later moves update them (StudentMoved).
        migrationBuilder.Sql("UPDATE diagnosis.student_diagnoses SET \"CurrentBranchId\" = \"BranchId\";");

        migrationBuilder.CreateIndex(
            name: "IX_student_diagnoses_CurrentBranchId_Status",
            schema: "diagnosis",
            table: "student_diagnoses",
            columns: new[] { "CurrentBranchId", "Status" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_student_diagnoses_CurrentBranchId_Status",
            schema: "diagnosis",
            table: "student_diagnoses");

        migrationBuilder.DropColumn(
            name: "CurrentBranchId",
            schema: "diagnosis",
            table: "student_diagnoses");
    }
}
