using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228041203_ErasedStudents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "anonymous_ieps",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousStudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                StartMonth = table.Column<DateOnly>(type: "date", nullable: true),
                EndMonth = table.Column<DateOnly>(type: "date", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_ieps", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "kept_medical_support",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Year = table.Column<int>(type: "integer", nullable: true),
                StaffNote = table.Column<string>(type: "text", nullable: true),
                Medications = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_kept_medical_support", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "anonymous_goals",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousIepId = table.Column<Guid>(type: "uuid", nullable: false),
                DomainId = table.Column<Guid>(type: "uuid", nullable: false),
                SubjectId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_goals", x => x.Id);
                table.ForeignKey(
                    name: "FK_anonymous_goals_anonymous_ieps_AnonymousIepId",
                    column: x => x.AnonymousIepId,
                    principalSchema: "iep",
                    principalTable: "anonymous_ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "anonymous_objectives",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousGoalId = table.Column<Guid>(type: "uuid", nullable: false),
                CatalogObjectiveId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                MeasurementType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Baseline = table.Column<decimal>(type: "numeric", nullable: true),
                Target = table.Column<decimal>(type: "numeric", nullable: true),
                MinimumAttempts = table.Column<int>(type: "integer", nullable: true),
                MasterySessions = table.Column<int>(type: "integer", nullable: false),
                MasteryConsecutive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_objectives", x => x.Id);
                table.ForeignKey(
                    name: "FK_anonymous_objectives_anonymous_goals_AnonymousGoalId",
                    column: x => x.AnonymousGoalId,
                    principalSchema: "iep",
                    principalTable: "anonymous_goals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "anonymous_session_results",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AnonymousObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                ServiceId = table.Column<Guid>(type: "uuid", nullable: false),
                Month = table.Column<DateOnly>(type: "date", nullable: true),
                Score = table.Column<int>(type: "integer", nullable: true),
                Quantity = table.Column<decimal>(type: "numeric", nullable: true),
                Correct = table.Column<int>(type: "integer", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: true),
                HelpGiven = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                IsFollowUpCheck = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_anonymous_session_results", x => x.Id);
                table.ForeignKey(
                    name: "FK_anonymous_session_results_anonymous_objectives_AnonymousObj~",
                    column: x => x.AnonymousObjectiveId,
                    principalSchema: "iep",
                    principalTable: "anonymous_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_goals_AnonymousIepId",
            schema: "iep",
            table: "anonymous_goals",
            column: "AnonymousIepId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_goals_DomainId",
            schema: "iep",
            table: "anonymous_goals",
            column: "DomainId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_goals_SubjectId",
            schema: "iep",
            table: "anonymous_goals",
            column: "SubjectId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_ieps_AnonymousStudentId",
            schema: "iep",
            table: "anonymous_ieps",
            column: "AnonymousStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_objectives_AnonymousGoalId",
            schema: "iep",
            table: "anonymous_objectives",
            column: "AnonymousGoalId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_objectives_CatalogObjectiveId",
            schema: "iep",
            table: "anonymous_objectives",
            column: "CatalogObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_session_results_AnonymousObjectiveId",
            schema: "iep",
            table: "anonymous_session_results",
            column: "AnonymousObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_anonymous_session_results_ServiceId",
            schema: "iep",
            table: "anonymous_session_results",
            column: "ServiceId");

        migrationBuilder.CreateIndex(
            name: "IX_kept_medical_support_StudentId",
            schema: "iep",
            table: "kept_medical_support",
            column: "StudentId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "anonymous_session_results",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "kept_medical_support",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "anonymous_objectives",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "anonymous_goals",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "anonymous_ieps",
            schema: "iep");
    }
}
