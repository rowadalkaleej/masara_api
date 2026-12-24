using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224160655_ResponseTimeAndClosing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsOverdueTold",
            schema: "conversations",
            table: "inbox_entries",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "WaitingSince",
            schema: "conversations",
            table: "inbox_entries",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

        // For the conversations there are, worked out from their messages: for a Supervisor (1) they wait since the first
        // message of a guardian after the last of a Supervisor, for a guardian (2) since that last one.
        migrationBuilder.Sql("""
            UPDATE conversations.inbox_entries e
            SET "WaitingSince" = COALESCE(CASE e."Status" WHEN 2 THEN answered.last ELSE asked.first END, c."LastMessageAt")
            FROM conversations.conversations c
            LEFT JOIN LATERAL (
                SELECT max(m."SentAt") AS last
                FROM conversations.messages m JOIN conversations.participants p ON p."Id" = m."ParticipantId"
                WHERE m."ConversationId" = c."Id" AND p."Source" = 'supervisors') answered ON true
            LEFT JOIN LATERAL (
                SELECT min(m."SentAt") AS first
                FROM conversations.messages m JOIN conversations.participants p ON p."Id" = m."ParticipantId"
                WHERE m."ConversationId" = c."Id" AND p."Source" <> 'supervisors' AND m."SentAt" > COALESCE(answered.last, '-infinity')) asked ON true
            WHERE c."Id" = e."ConversationId";
            """);

        // Those that wait for a Supervisor (1) waited before there was a response time, so nobody is reminded of them. The mark
        // in the inbox still shows, and the next time they wait they are reminded as usual.
        migrationBuilder.Sql("""UPDATE conversations.inbox_entries SET "IsOverdueTold" = true WHERE "Status" = 1;""");

        migrationBuilder.CreateTable(
            name: "response_time",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<short>(type: "smallint", nullable: false),
                WorkingDays = table.Column<int>(type: "integer", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_response_time", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_inbox_entries_Status_WaitingSince",
            schema: "conversations",
            table: "inbox_entries",
            columns: new[] { "Status", "WaitingSince" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "response_time",
            schema: "conversations");

        migrationBuilder.DropIndex(
            name: "IX_inbox_entries_Status_WaitingSince",
            schema: "conversations",
            table: "inbox_entries");

        migrationBuilder.DropColumn(
            name: "IsOverdueTold",
            schema: "conversations",
            table: "inbox_entries");

        migrationBuilder.DropColumn(
            name: "WaitingSince",
            schema: "conversations",
            table: "inbox_entries");
    }
}
