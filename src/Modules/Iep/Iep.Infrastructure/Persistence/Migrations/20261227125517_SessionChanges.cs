using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227125517_SessionChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_planned",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.AddColumn<bool>(
            name: "IsHiddenFromGuardians",
            schema: "iep",
            table: "iep_sessions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NotHeldAt",
            schema: "iep",
            table: "iep_sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "NotHeldBy",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NotHeldReason",
            schema: "iep",
            table: "iep_sessions",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NotHeldText",
            schema: "iep",
            table: "iep_sessions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SubstituteId",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_session_changes",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                MadeBy = table.Column<Guid>(type: "uuid", nullable: false),
                MadeAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "text", nullable: false),
                Before = table.Column<string>(type: "jsonb", nullable: false),
                After = table.Column<string>(type: "jsonb", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RejectReason = table.Column<string>(type: "text", nullable: true),
                RejectCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_changes", x => x.Id);
                table.CheckConstraint("ck_iep_session_changes_decided", "(\"Status\" IN ('Accepted', 'Rejected')) = (\"DecidedAt\" IS NOT NULL) AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL OR \"RejectCode\" IS NOT NULL) AND (\"Status\" = 'Rejected') = (\"RejectReason\" IS NOT NULL OR \"RejectCode\" IS NOT NULL) AND (\"RejectReason\" IS NULL OR \"RejectCode\" IS NULL)");
                table.ForeignKey(
                    name: "FK_iep_session_changes_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        // The IEPs that have ended already, as one does from now on: its Planned sessions are Not held since its end, and no Draft runs. The deferred
        // check of the numbers is over before the table changes again.
        migrationBuilder.Sql(
            """
            UPDATE iep.iep_sessions s SET "Status" = 'NotHeld', "NotHeldReason" = 'IepEnded', "NotHeldAt" = i."EndedAt"
                FROM iep.iep_session_services v JOIN iep.ieps i ON i."Id" = v."IepId"
                WHERE v."Id" = s."SessionServiceId" AND i."Status" IN ('Completed', 'Cancelled') AND s."Status" = 'Planned';
            UPDATE iep.iep_sessions s SET "RunningSince" = NULL
                FROM iep.iep_session_services v JOIN iep.ieps i ON i."Id" = v."IepId"
                WHERE v."Id" = s."SessionServiceId" AND i."Status" IN ('Completed', 'Cancelled') AND s."RunningSince" IS NOT NULL;
            SET CONSTRAINTS ALL IMMEDIATE;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_SubstituteId",
            schema: "iep",
            table: "iep_sessions",
            column: "SubstituteId");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_not_held",
            schema: "iep",
            table: "iep_sessions",
            sql: "(\"Status\" = 'NotHeld') = (\"NotHeldReason\" IS NOT NULL) AND (\"NotHeldReason\" IS NULL) = (\"NotHeldAt\" IS NULL) AND COALESCE(\"NotHeldReason\" = 'Other', FALSE) = (\"NotHeldText\" IS NOT NULL) AND COALESCE(\"NotHeldReason\" <> 'IepEnded', FALSE) = (\"NotHeldBy\" IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_planned",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"Status\" NOT IN ('Planned', 'NotHeld') OR (\"RecordedBy\" IS NULL AND \"HeldDate\" IS NULL AND \"ActualMinutes\" IS NULL AND \"SessionNote\" IS NULL AND \"InternalNote\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_substitute",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"SubstituteId\" IS NULL OR \"SubstituteId\" <> \"ProviderId\"");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_changes_SessionId",
            schema: "iep",
            table: "iep_session_changes",
            column: "SessionId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_session_changes_one_waiting",
            schema: "iep",
            table: "iep_session_changes",
            column: "SessionId",
            unique: true,
            filter: "\"Status\" = 'Waiting'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_session_changes",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_iep_sessions_SubstituteId",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_not_held",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_planned",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_substitute",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.Sql(
            """
            UPDATE iep.iep_sessions SET "Status" = 'Planned' WHERE "NotHeldReason" = 'IepEnded';
            SET CONSTRAINTS ALL IMMEDIATE;
            """);

        migrationBuilder.DropColumn(
            name: "IsHiddenFromGuardians",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "NotHeldAt",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "NotHeldBy",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "NotHeldReason",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "NotHeldText",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "SubstituteId",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_planned",
            schema: "iep",
            table: "iep_sessions",
            sql: "\"Status\" <> 'Planned' OR (\"RecordedBy\" IS NULL AND \"HeldDate\" IS NULL AND \"ActualMinutes\" IS NULL AND \"SessionNote\" IS NULL AND \"InternalNote\" IS NULL)");
    }
}
