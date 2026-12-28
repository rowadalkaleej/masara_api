using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228211255_ReportRequestLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "report_request_links",
            schema: "conversations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                LinkedBy = table.Column<Guid>(type: "uuid", nullable: false),
                LinkedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RemovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_report_request_links", x => x.Id);
                table.ForeignKey(
                    name: "FK_report_request_links_conversations_ConversationId",
                    column: x => x.ConversationId,
                    principalSchema: "conversations",
                    principalTable: "conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_report_request_links_ConversationId",
            schema: "conversations",
            table: "report_request_links",
            column: "ConversationId");

        migrationBuilder.CreateIndex(
            name: "IX_report_request_links_standing",
            schema: "conversations",
            table: "report_request_links",
            columns: new[] { "ConversationId", "ReportId" },
            unique: true,
            filter: "\"RemovedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "report_request_links",
            schema: "conversations");
    }
}
