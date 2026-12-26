using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226151018_HistoryActions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "HiddenAt",
            schema: "conversations",
            table: "conversations",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "MessageId",
            schema: "conversations",
            table: "audit_entries",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "FromStudentId",
            schema: "conversations",
            table: "audit_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ToStudentId",
            schema: "conversations",
            table: "audit_entries",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HiddenAt",
            schema: "conversations",
            table: "conversations");

        migrationBuilder.DropColumn(
            name: "FromStudentId",
            schema: "conversations",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "ToStudentId",
            schema: "conversations",
            table: "audit_entries");

        migrationBuilder.AlterColumn<Guid>(
            name: "MessageId",
            schema: "conversations",
            table: "audit_entries",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
