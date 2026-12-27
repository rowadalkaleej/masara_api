using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227164958_ActivityRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "activity_requests",
            schema: "conversations",
            columns: table => new
            {
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_activity_requests", x => x.ConversationId);
                table.ForeignKey(
                    name: "FK_activity_requests_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "requested_activities",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                Position = table.Column<short>(type: "smallint", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveAr = table.Column<string>(type: "text", nullable: true),
                ObjectiveEn = table.Column<string>(type: "text", nullable: true),
                InstructionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                InstructionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DueOn = table.Column<DateOnly>(type: "date", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_requested_activities", x => x.Id);
                table.ForeignKey(
                    name: "FK_requested_activities_activity_requests_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "activity_requests",
                    principalColumn: "ConversationId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "done_marks",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ActivityId = table.Column<Guid>(type: "uuid", nullable: false),
                MarkedBy = table.Column<Guid>(type: "uuid", nullable: false),
                MarkedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Note = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                PhotoName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PhotoContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                PhotoSize = table.Column<long>(type: "bigint", nullable: true),
                PhotoStorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                RemovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_done_marks", x => x.Id);
                table.ForeignKey(
                    name: "FK_done_marks_requested_activities_ActivityId",
                    column: x => x.ActivityId,
                    principalSchema: "conversations",
                    principalTable: "requested_activities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_activity_requests_IepId",
            schema: "conversations",
            table: "activity_requests",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_done_marks_ActivityId",
            schema: "conversations",
            table: "done_marks",
            column: "ActivityId");

        migrationBuilder.CreateIndex(
            name: "IX_done_marks_standing",
            schema: "conversations",
            table: "done_marks",
            column: "ActivityId",
            unique: true,
            filter: "\"RemovedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_requested_activities_ConversationId_Position",
            schema: "conversations",
            table: "requested_activities",
            columns: new[] { "ConversationId", "Position" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "done_marks",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "requested_activities",
            schema: "conversations");

        migrationBuilder.DropTable(
            name: "activity_requests",
            schema: "conversations");
    }
}
