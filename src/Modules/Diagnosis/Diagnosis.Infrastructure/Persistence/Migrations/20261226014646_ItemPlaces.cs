using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226014646_ItemPlaces : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "section_item_places",
            schema: "diagnosis",
            columns: table => new
            {
                SectionItemId = table.Column<Guid>(type: "uuid", nullable: false),
                ChecklistId = table.Column<Guid>(type: "uuid", nullable: false),
                SectionAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                SectionEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_section_item_places", x => new { x.SectionItemId, x.ChecklistId });
                table.ForeignKey(
                    name: "FK_section_item_places_section_items_SectionItemId",
                    column: x => x.SectionItemId,
                    principalSchema: "diagnosis",
                    principalTable: "section_items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.Sql("""
            INSERT INTO diagnosis.section_item_places ("SectionItemId", "ChecklistId", "SectionAr", "SectionEn", "Position")
            SELECT "Id", "ChecklistId", "ChecklistSectionAr", "ChecklistSectionEn", "Position" FROM diagnosis.section_items WHERE "ChecklistId" IS NOT NULL;
            """);

        migrationBuilder.DropColumn(
            name: "ChecklistId",
            schema: "diagnosis",
            table: "section_items");

        migrationBuilder.DropColumn(
            name: "ChecklistSectionAr",
            schema: "diagnosis",
            table: "section_items");

        migrationBuilder.DropColumn(
            name: "ChecklistSectionEn",
            schema: "diagnosis",
            table: "section_items");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ChecklistId",
            schema: "diagnosis",
            table: "section_items",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ChecklistSectionAr",
            schema: "diagnosis",
            table: "section_items",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ChecklistSectionEn",
            schema: "diagnosis",
            table: "section_items",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        // An item has one checklist again: the one it is shown at.
        migrationBuilder.Sql("""
            UPDATE diagnosis.section_items i SET "ChecklistId" = p."ChecklistId", "ChecklistSectionAr" = p."SectionAr", "ChecklistSectionEn" = p."SectionEn"
            FROM (SELECT DISTINCT ON ("SectionItemId") * FROM diagnosis.section_item_places ORDER BY "SectionItemId", "Position" DESC) p
            WHERE p."SectionItemId" = i."Id";
            """);

        migrationBuilder.DropTable(
            name: "section_item_places",
            schema: "diagnosis");
    }
}
