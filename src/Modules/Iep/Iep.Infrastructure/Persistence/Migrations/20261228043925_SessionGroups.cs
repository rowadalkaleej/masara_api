using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228043925_SessionGroups : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "GroupId",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "GroupId",
            schema: "iep",
            table: "class_schedule_places",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_GroupId",
            schema: "iep",
            table: "iep_sessions",
            column: "GroupId",
            filter: "\"GroupId\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_group",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"GroupId\" IS NULL OR (\"PlannedDate\" IS NOT NULL AND \"Status\" <> 'NotHeld')");

        migrationBuilder.CreateIndex(
            name: "IX_class_schedule_places_GroupId",
            schema: "iep",
            table: "class_schedule_places",
            column: "GroupId",
            filter: "\"GroupId\" IS NOT NULL");

        // The sessions of one group run together, and all others still do not. A session without a group is one by itself.
        ReplaceRunningConstraints(migrationBuilder, "(COALESCE(\"GroupId\", \"Id\")) WITH <>,");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Those of a group can run at the same moment, which the old constraints refuse. They stay Drafts with all that was recorded, and run no longer. The
        // deferred check of the numbers is over before the table changes again.
        migrationBuilder.Sql(
            """
            UPDATE iep.iep_sessions SET "RunningSince" = NULL WHERE "RunningSince" IS NOT NULL AND "GroupId" IS NOT NULL;
            SET CONSTRAINTS ALL IMMEDIATE;
            """);
        ReplaceRunningConstraints(migrationBuilder, string.Empty);

        migrationBuilder.DropIndex(
            name: "IX_iep_sessions_GroupId",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_group",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropIndex(
            name: "IX_class_schedule_places_GroupId",
            schema: "iep",
            table: "class_schedule_places");

        migrationBuilder.DropColumn(
            name: "GroupId",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "GroupId",
            schema: "iep",
            table: "class_schedule_places");
    }

    /// <summary>As in the migration SessionsLeftOpen, which says what they are.</summary>
    /// <param name="also">What else two sessions have to differ in to be in the way of each other.</param>
    private static void ReplaceRunningConstraints(MigrationBuilder migrationBuilder, string also)
    {
        foreach ((string name, string of) in new[] { ("teacher", "COALESCE(\"SubstituteId\", \"ProviderId\")"), ("room", "\"RoomId\"") })
        {
            migrationBuilder.Sql(
                $"""
                ALTER TABLE iep.iep_sessions DROP CONSTRAINT ex_iep_sessions_running_{name};
                ALTER TABLE iep.iep_sessions ADD CONSTRAINT ex_iep_sessions_running_{name} EXCLUDE USING gist (
                    ({of}) WITH =,
                    {also}
                    numrange(
                        extract(epoch FROM "RunningSince" - timestamptz '2000-01-01 00:00:00+00'),
                        extract(epoch FROM "RunningSince" - timestamptz '2000-01-01 00:00:00+00') + 120 * "Minutes") WITH &&)
                    WHERE ("RunningSince" IS NOT NULL);
                """);
        }
    }
}
