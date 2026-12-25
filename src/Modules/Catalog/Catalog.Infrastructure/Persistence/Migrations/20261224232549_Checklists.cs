using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224232549_Checklists : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "checklist_versions",
            schema: "catalog",
            columns: table => new
            {
                ChecklistId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Items = table.Column<string>(type: "jsonb", nullable: false),
                Content = table.Column<string>(type: "jsonb", nullable: true),
                UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_checklist_versions", x => new { x.ChecklistId, x.Number });
                table.ForeignKey(
                    name: "FK_checklist_versions_definitions_ChecklistId",
                    column: x => x.ChecklistId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "checklist_versions",
            schema: "catalog");
    }
}
