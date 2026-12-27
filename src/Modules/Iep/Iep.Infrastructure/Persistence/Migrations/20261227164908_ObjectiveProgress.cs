using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227164908_ObjectiveProgress : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsBaselineFromSession",
            schema: "iep",
            table: "iep_objectives",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "iep_objective_marks",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Value = table.Column<decimal>(type: "numeric", nullable: true),
                MasterySessions = table.Column<int>(type: "integer", nullable: true),
                MasteryConsecutive = table.Column<bool>(type: "boolean", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_objective_marks", x => x.Id);
                table.CheckConstraint("ck_iep_objective_marks_kind", "(\"Kind\" = 'MasteryRule') = (\"MasterySessions\" IS NOT NULL) AND (\"MasterySessions\" IS NULL) = (\"MasteryConsecutive\" IS NULL) AND (\"Value\" IS NULL OR \"Kind\" IN ('Target', 'Baseline')) AND (\"Value\" IS NOT NULL OR \"Kind\" <> 'Target')");
                table.ForeignKey(
                    name: "FK_iep_objective_marks_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_objective_marks_ObjectiveId_At",
            schema: "iep",
            table: "iep_objective_marks",
            columns: new[] { "ObjectiveId", "At" });

        // The objectives get the status that their Complete sessions give them, by the rule of the code at this moment, and nobody is told. What a Supervisor
        // decided stays. In a row, only the last sessions that count are looked at.
        migrationBuilder.Sql(
            """
            WITH results AS (
                SELECT o."Id" AS objective, o."MasterySessions" AS needed, o."MasteryConsecutive" AS in_a_row, s."HeldDate" AS held, s."Number" AS number, s."Id" AS session,
                    COALESCE(r."Attempts" >= o."MinimumAttempts", TRUE) AS counts,
                    CASE WHEN o."Direction" IS NOT DISTINCT FROM 'LowerIsBetter' THEN v.value <= o."Target" ELSE v.value >= o."Target" END AS reaches
                FROM iep.iep_session_results r
                JOIN iep.iep_sessions s ON s."Id" = r."SessionId" AND s."Status" = 'Complete'
                JOIN iep.iep_objectives o ON o."Id" = r."ObjectiveId" AND o."Status" = 'NotStarted' AND COALESCE(o."OwnText", 'Approved') = 'Approved'
                CROSS JOIN LATERAL (SELECT COALESCE(r."Score", r."Quantity", 100.0 * r."Correct" / r."Attempts") AS value) v),
            counted AS (
                SELECT objective, reaches, in_a_row, needed, row_number() OVER (PARTITION BY objective ORDER BY held DESC, number DESC, session DESC) AS back
                FROM results WHERE counts),
            met AS (
                SELECT objective FROM counted WHERE reaches AND (NOT in_a_row OR back <= needed) GROUP BY objective, needed HAVING count(*) >= needed)
            UPDATE iep.iep_objectives o SET "Status" = CASE WHEN o."Id" IN (SELECT objective FROM met) THEN 'RuleMet' ELSE 'InProgress' END
                WHERE o."Id" IN (SELECT objective FROM results);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""UPDATE iep.iep_objectives SET "Status" = 'NotStarted' WHERE "Status" IN ('InProgress', 'RuleMet');""");

        migrationBuilder.DropTable(
            name: "iep_objective_marks",
            schema: "iep");

        migrationBuilder.DropColumn(
            name: "IsBaselineFromSession",
            schema: "iep",
            table: "iep_objectives");
    }
}
