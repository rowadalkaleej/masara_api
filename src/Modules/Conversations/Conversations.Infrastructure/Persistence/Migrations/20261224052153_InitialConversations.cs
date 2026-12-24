using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224052153_InitialConversations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "conversations");

        migrationBuilder.CreateTable(
            name: "conversations",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastMessageAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_conversations", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "inbox_entries",
            schema: "conversations",
            columns: table => new
            {
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_inbox_entries", x => x.ConversationId);
                table.ForeignKey(
                    name: "FK_inbox_entries_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "participants",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                Position = table.Column<short>(type: "smallint", nullable: false),
                Source = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                Permission = table.Column<short>(type: "smallint", nullable: false),
                Notification = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_participants", x => x.Id);
                table.ForeignKey(
                    name: "FK_participants_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "messages",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                ParticipantId = table.Column<Guid>(type: "uuid", nullable: false),
                AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_messages", x => x.Id);
                table.ForeignKey(
                    name: "FK_messages_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_messages_participants_ParticipantId",
                    column: x => x.ParticipantId,
                    principalSchema: "conversations",
                    principalTable: "participants",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_conversations_StudentId_LastMessageAt",
            schema: "conversations",
            table: "conversations",
            columns: new[] { "StudentId", "LastMessageAt" });

        migrationBuilder.CreateIndex(
            name: "IX_messages_ConversationId_SentAt",
            schema: "conversations",
            table: "messages",
            columns: new[] { "ConversationId", "SentAt" });

        migrationBuilder.CreateIndex(
            name: "IX_messages_ParticipantId",
            schema: "conversations",
            table: "messages",
            column: "ParticipantId");

        migrationBuilder.CreateIndex(
            name: "IX_participants_ConversationId_Position",
            schema: "conversations",
            table: "participants",
            columns: new[] { "ConversationId", "Position" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "inbox_entries",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "messages",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "participants",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "conversations",
            schema: "conversations");
    }
}
