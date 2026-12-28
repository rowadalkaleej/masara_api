using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228190948_ObjectivesToReview : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReopenedAt",
            schema: "iep",
            table: "ieps",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "AddedAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RuleMetAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_review_flags",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                RaisedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ClearedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AnsweredBy = table.Column<Guid>(type: "uuid", nullable: true),
                AnswerNote = table.Column<string>(type: "text", nullable: true),
                DismissedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DismissedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DismissNote = table.Column<string>(type: "text", nullable: true),
                WaitsAgainAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_review_flags", x => x.Id);
                table.CheckConstraint("ck_iep_review_flags_answered", "(\"AnsweredAt\" IS NULL) = (\"AnsweredBy\" IS NULL) AND (\"AnsweredAt\" IS NOT NULL OR \"AnswerNote\" IS NULL AND \"WaitsAgainAt\" IS NULL)");
                table.CheckConstraint("ck_iep_review_flags_closed", "\"ClearedAt\" IS NULL OR \"DismissedAt\" IS NULL");
                table.CheckConstraint("ck_iep_review_flags_dismissed", "(\"DismissedAt\" IS NULL) = (\"DismissedBy\" IS NULL) AND (\"DismissedAt\" IS NULL) = (\"DismissNote\" IS NULL)");
                table.ForeignKey(
                    name: "FK_iep_review_flags_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "reassignment_notices",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reassignment_notices", x => x.IepId);
                table.ForeignKey(
                    name: "FK_reassignment_notices_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // The id of an objective says when it was made: it is a UUID of version 7, which begins with the milliseconds. One that is Rule met waits since the last
        // Complete session with a result of it: what happened after that is not known. The history has the last reopening of an IEP.
        migrationBuilder.Sql(
            """
            UPDATE iep.iep_objectives SET "AddedAt" = to_timestamp(('x' || left(replace("Id"::text, '-', ''), 12))::bit(48)::bigint / 1000.0);
            UPDATE iep.iep_objectives o SET "RuleMetAt" = COALESCE((
                SELECT max(COALESCE(s."CompletedAt", s."SignedAt")) FROM iep.iep_session_results r
                JOIN iep.iep_sessions s ON s."Id" = r."SessionId" AND s."Status" = 'Complete' WHERE r."ObjectiveId" = o."Id"), now())
                WHERE o."Status" = 'RuleMet';
            UPDATE iep.ieps i SET "ReopenedAt" = (SELECT max(h."DoneAt") FROM iep.iep_history h WHERE h."IepId" = i."Id" AND h."Kind" = 'Reopened');
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_rule_met",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"Status\" = 'RuleMet') = (\"RuleMetAt\" is not null)");

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_flags_ObjectiveId",
            schema: "iep",
            table: "iep_review_flags",
            column: "ObjectiveId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_review_flags_one_open",
            schema: "iep",
            table: "iep_review_flags",
            columns: new[] { "ObjectiveId", "Kind" },
            unique: true,
            filter: "\"ClearedAt\" IS NULL AND \"DismissedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_review_flags",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "reassignment_notices",
            schema: "iep");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_rule_met",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "ReopenedAt",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "AddedAt",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "RuleMetAt",
            schema: "iep",
            table: "iep_objectives");
    }
}
