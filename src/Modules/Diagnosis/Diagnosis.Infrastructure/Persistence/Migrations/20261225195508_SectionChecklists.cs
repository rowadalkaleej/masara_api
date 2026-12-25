using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225195508_SectionChecklists : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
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

        migrationBuilder.AddColumn<string>(
            name: "YesNo",
            schema: "diagnosis",
            table: "section_items",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "section_checklists",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SectionId = table.Column<Guid>(type: "uuid", nullable: false),
                ChecklistId = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                VersionNumber = table.Column<int>(type: "integer", nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_section_checklists", x => x.Id);
                table.ForeignKey(
                    name: "FK_section_checklists_sections_SectionId",
                    column: x => x.SectionId,
                    principalSchema: "diagnosis",
                    principalTable: "sections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_section_checklists_ChecklistId",
            schema: "diagnosis",
            table: "section_checklists",
            column: "ChecklistId");

        migrationBuilder.CreateIndex(
            name: "IX_section_checklists_SectionId_ChecklistId",
            schema: "diagnosis",
            table: "section_checklists",
            columns: new[] { "SectionId", "ChecklistId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "section_checklists",
            schema: "diagnosis");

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

        migrationBuilder.DropColumn(
            name: "YesNo",
            schema: "diagnosis",
            table: "section_items");
    }
}
