using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226142650_CareTeamMembersTakePart : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "AddedAt",
            schema: "conversations",
            table: "participants",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "AddedBy",
            schema: "conversations",
            table: "participants",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RemovedAt",
            schema: "conversations",
            table: "participants",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RemovedBy",
            schema: "conversations",
            table: "participants",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "UserId",
            schema: "conversations",
            table: "participants",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_participants_UserId_ConversationId",
            schema: "conversations",
            table: "participants",
            columns: new[] { "UserId", "ConversationId" },
            unique: true,
            filter: "\"UserId\" IS NOT NULL AND \"RemovedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_participants_UserId_ConversationId",
            schema: "conversations",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "AddedAt",
            schema: "conversations",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "AddedBy",
            schema: "conversations",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "RemovedAt",
            schema: "conversations",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "RemovedBy",
            schema: "conversations",
            table: "participants");

        migrationBuilder.DropColumn(
            name: "UserId",
            schema: "conversations",
            table: "participants");
    }
}
