using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228222748_AuditOfRemovedReports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "ReportFirstDay",
            schema: "conversations",
            table: "audit_entries",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "ReportId",
            schema: "conversations",
            table: "audit_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ReportLastDay",
            schema: "conversations",
            table: "audit_entries",
            type: "date",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ReportFirstDay",
            schema: "conversations",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "ReportId",
            schema: "conversations",
            table: "audit_entries");

        migrationBuilder.DropColumn(
            name: "ReportLastDay",
            schema: "conversations",
            table: "audit_entries");
    }
}
