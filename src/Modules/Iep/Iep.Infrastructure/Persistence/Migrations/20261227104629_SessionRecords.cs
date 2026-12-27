using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227104629_SessionRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ActualMinutes",
            schema: "iep",
            table: "iep_sessions",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CompletedAt",
            schema: "iep",
            table: "iep_sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CompletedBy",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "HeldDate",
            schema: "iep",
            table: "iep_sessions",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "InternalNote",
            schema: "iep",
            table: "iep_sessions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RecordedBy",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RunningSince",
            schema: "iep",
            table: "iep_sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SessionNote",
            schema: "iep",
            table: "iep_sessions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "SignedAt",
            schema: "iep",
            table: "iep_sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SignedBy",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_session_results",
            schema: "iep",
            columns: table => new
            {
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                MeasurementType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Score = table.Column<int>(type: "integer", nullable: true),
                Quantity = table.Column<decimal>(type: "numeric", nullable: true),
                Correct = table.Column<int>(type: "integer", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: true),
                HelpGiven = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                Note = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_results", x => new { x.SessionId, x.ObjectiveId });
                table.CheckConstraint("ck_iep_session_results_shape", "CASE \"MeasurementType\" WHEN 'Rating' THEN \"Score\" IS NOT NULL AND \"Score\" BETWEEN 0 AND 10 AND \"Quantity\" IS NULL AND \"Correct\" IS NULL AND \"Attempts\" IS NULL AND \"HelpGiven\" IS NULL WHEN 'Quantity' THEN \"Quantity\" IS NOT NULL AND \"Quantity\" BETWEEN 0 AND 1000000 AND \"Score\" IS NULL AND \"Correct\" IS NULL AND \"Attempts\" IS NULL WHEN 'PercentCorrect' THEN \"Correct\" IS NOT NULL AND \"Attempts\" IS NOT NULL AND \"Attempts\" >= 1 AND \"Correct\" BETWEEN 0 AND \"Attempts\" AND \"Score\" IS NULL AND \"Quantity\" IS NULL ELSE FALSE END");
                table.ForeignKey(
                    name: "FK_iep_session_results_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_iep_session_results_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id");
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_actual_minutes",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"ActualMinutes\" IS NULL OR \"ActualMinutes\" BETWEEN 1 AND 1440");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_complete",
            schema: "iep",
            table: "iep_sessions",
            sql: "(\"Status\" <> 'Complete' OR (\"HeldDate\" IS NOT NULL AND \"ActualMinutes\" IS NOT NULL)) AND (\"CompletedBy\" IS NULL) = (\"CompletedAt\" IS NULL) AND (\"CompletedBy\" IS NULL OR \"Status\" = 'Complete')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_planned",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"Status\" <> 'Planned' OR (\"RecordedBy\" IS NULL AND \"HeldDate\" IS NULL AND \"ActualMinutes\" IS NULL AND \"SessionNote\" IS NULL AND \"InternalNote\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_recorded",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"Status\" NOT IN ('Draft', 'Incomplete', 'Complete') OR \"RecordedBy\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_running",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"RunningSince\" IS NULL OR \"Status\" = 'Draft'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_signed",
            schema: "iep",
            table: "iep_sessions",
            sql: "(\"Status\" IN ('Incomplete', 'Complete')) = (\"SignedBy\" IS NOT NULL) AND (\"SignedBy\" IS NULL) = (\"SignedAt\" IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_results_ObjectiveId",
            schema: "iep",
            table: "iep_session_results",
            column: "ObjectiveId");

        // A result has the measurement type of its objective, which so keeps it from the first result on.
        migrationBuilder.Sql(
            """
            ALTER TABLE iep.iep_objectives ADD CONSTRAINT ux_iep_objectives_measure UNIQUE ("Id", "MeasurementType");
            ALTER TABLE iep.iep_session_results ADD CONSTRAINT "FK_iep_session_results_measure"
                FOREIGN KEY ("ObjectiveId", "MeasurementType") REFERENCES iep.iep_objectives ("Id", "MeasurementType");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_session_results",
            schema: "iep");

        migrationBuilder.Sql("ALTER TABLE iep.iep_objectives DROP CONSTRAINT ux_iep_objectives_measure;");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_actual_minutes",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_complete",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_planned",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_recorded",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_running",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_signed",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "ActualMinutes",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "CompletedAt",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "CompletedBy",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "HeldDate",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "InternalNote",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "RecordedBy",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "RunningSince",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "SessionNote",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "SignedAt",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "SignedBy",
            schema: "iep",
            table: "iep_sessions");
    }
}
