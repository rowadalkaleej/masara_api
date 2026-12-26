using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226191155_NotificationsHandled : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_notifications_unread",
            schema: "notifications",
            table: "notifications");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "HandledAt",
            schema: "notifications",
            table: "notifications",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "SubjectId",
            schema: "notifications",
            table: "notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_notifications_Link_UserId",
            schema: "notifications",
            table: "notifications",
            columns: new[] { "Link", "UserId" });

        migrationBuilder.CreateIndex(
            name: "ix_notifications_unread",
            schema: "notifications",
            table: "notifications",
            column: "UserId",
            filter: "\"ReadAt\" IS NULL AND \"HandledAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_notifications_Link_UserId",
            schema: "notifications",
            table: "notifications");

        migrationBuilder.DropIndex(
            name: "ix_notifications_unread",
            schema: "notifications",
            table: "notifications");

        migrationBuilder.DropColumn(
            name: "HandledAt",
            schema: "notifications",
            table: "notifications");

        migrationBuilder.DropColumn(
            name: "SubjectId",
            schema: "notifications",
            table: "notifications");

        migrationBuilder.CreateIndex(
            name: "ix_notifications_unread",
            schema: "notifications",
            table: "notifications",
            column: "UserId",
            filter: "\"ReadAt\" IS NULL");
    }
}
