using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227200235_SessionsLeftOpen : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "left_open_notices",
            schema: "iep",
            columns: table => new
            {
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                RunningSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ToldAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_left_open_notices", x => new { x.SessionId, x.RunningSince });
                table.ForeignKey(
                    name: "FK_left_open_notices_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_RunningSince",
            schema: "iep",
            table: "iep_sessions",
            column: "RunningSince",
            filter: "\"RunningSince\" IS NOT NULL");

        // Until now nothing looked whether another session ran, so there can be Drafts that ran at the same moment, and some that nobody saved for weeks. They stay
        // Drafts with all that was recorded, and none of them runs. The deferred check of the numbers is over before the table changes again.
        migrationBuilder.Sql(
            """
            UPDATE iep.iep_sessions SET "RunningSince" = NULL WHERE "RunningSince" IS NOT NULL;
            SET CONSTRAINTS ALL IMMEDIATE;
            """);

        // Who holds a session and a Room are in one running session at a moment. A session runs for twice its planned length at most, here in seconds since a fixed
        // moment, because an index takes no calculation that could depend on a time zone. The 120 is Session.LongestRun in seconds for each minute: another limit
        // needs these constraints anew.
        foreach ((string name, string of) in new[] { ("teacher", "COALESCE(\"SubstituteId\", \"ProviderId\")"), ("room", "\"RoomId\"") })
        {
            migrationBuilder.Sql(
                $"""
                ALTER TABLE iep.iep_sessions ADD CONSTRAINT ex_iep_sessions_running_{name} EXCLUDE USING gist (
                    ({of}) WITH =,
                    numrange(
                        extract(epoch FROM "RunningSince" - timestamptz '2000-01-01 00:00:00+00'),
                        extract(epoch FROM "RunningSince" - timestamptz '2000-01-01 00:00:00+00') + 120 * "Minutes") WITH &&)
                    WHERE ("RunningSince" IS NOT NULL);
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE iep.iep_sessions DROP CONSTRAINT ex_iep_sessions_running_room;");
        migrationBuilder.Sql("ALTER TABLE iep.iep_sessions DROP CONSTRAINT ex_iep_sessions_running_teacher;");
        migrationBuilder.DropTable(
            name: "left_open_notices",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_iep_sessions_RunningSince",
            schema: "iep",
            table: "iep_sessions");
    }
}
