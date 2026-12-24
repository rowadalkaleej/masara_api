using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224063430_AttachmentsChangesAndAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "Moderation",
            schema: "conversations",
            table: "participants",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "EditedAt",
            schema: "conversations",
            table: "messages",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "State",
            schema: "conversations",
            table: "messages",
            type: "smallint",
            nullable: false,
            defaultValue: (short)1);

        // The messages there are become Normal (the default above). The Questions there are get the moderation a new one
        // is opened with: guardians' messages can be hidden (4); Supervisors hide them and read the audit (1 + 2).
        migrationBuilder.Sql("""
            UPDATE conversations.participants
            SET "Moderation" = CASE "Source" WHEN 'guardians' THEN 4 WHEN 'supervisors' THEN 3 ELSE 0 END;
            """);

        migrationBuilder.CreateTable(
            name: "attachments",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                Position = table.Column<short>(type: "smallint", nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                Size = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_attachments", x => x.Id);
                table.ForeignKey(
                    name: "FK_attachments_messages_MessageId",
                    column: x => x.MessageId,
                    principalSchema: "conversations",
                    principalTable: "messages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "audit_entries",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<short>(type: "smallint", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                OldText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                NewText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_audit_entries", x => x.Id);
                table.ForeignKey(
                    name: "FK_audit_entries_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_audit_entries_messages_MessageId",
                    column: x => x.MessageId,
                    principalSchema: "conversations",
                    principalTable: "messages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_attachments_MessageId_Position",
            schema: "conversations",
            table: "attachments",
            columns: new[] { "MessageId", "Position" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_audit_entries_ConversationId_At",
            schema: "conversations",
            table: "audit_entries",
            columns: new[] { "ConversationId", "At" });

        migrationBuilder.CreateIndex(
            name: "IX_audit_entries_MessageId",
            schema: "conversations",
            table: "audit_entries",
            column: "MessageId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "attachments",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "audit_entries",
            schema: "conversations");

        migrationBuilder.DropColumn(
            name: "Moderation",
            schema: "conversations",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "EditedAt",
            schema: "conversations",
            table: "messages");

        migrationBuilder.DropColumn(
            name: "State",
            schema: "conversations",
            table: "messages");
    }
}
