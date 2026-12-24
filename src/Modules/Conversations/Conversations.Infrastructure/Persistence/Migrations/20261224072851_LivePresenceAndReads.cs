using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224072851_LivePresenceAndReads : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "Visibility",
            schema: "conversations",
            table: "participants",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        // The Questions there are get what a new one is opened with: guardians' presence is seen, their reading recorded
        // and their name given when they type (2 + 8 + 16); Supervisors see presence and reading (1 + 4).
        migrationBuilder.Sql("""
            UPDATE conversations.participants
            SET "Visibility" = CASE "Source" WHEN 'guardians' THEN 26 WHEN 'supervisors' THEN 5 ELSE 0 END;
            """);

        migrationBuilder.CreateTable(
            name: "last_seen",
            schema: "conversations",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_last_seen", x => x.UserId);
            });

        migrationBuilder.CreateTable(
            name: "message_reads",
            schema: "conversations",
            columns: table => new
            {
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_message_reads", x => new { x.MessageId, x.UserId });
                table.ForeignKey(
                    name: "FK_message_reads_messages_MessageId",
                    column: x => x.MessageId,
                    principalSchema: "conversations",
                    principalTable: "messages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "read_marks",
            schema: "conversations",
            columns: table => new
            {
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_read_marks", x => new { x.ConversationId, x.UserId });
                table.ForeignKey(
                    name: "FK_read_marks_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_read_marks_messages_MessageId",
                    column: x => x.MessageId,
                    principalSchema: "conversations",
                    principalTable: "messages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_read_marks_MessageId",
            schema: "conversations",
            table: "read_marks",
            column: "MessageId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "last_seen",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "message_reads",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "read_marks",
            schema: "conversations");

        migrationBuilder.DropColumn(
            name: "Visibility",
            schema: "conversations",
            table: "participants");
    }
}
