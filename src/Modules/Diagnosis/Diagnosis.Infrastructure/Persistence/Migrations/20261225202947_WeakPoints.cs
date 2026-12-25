using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225202947_WeakPoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "WeakPointLineOverride",
            schema: "diagnosis",
            table: "educational_diagnoses",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "item_proposals",
            schema: "diagnosis",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SectionItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Priority = table.Column<int>(type: "integer", nullable: true),
                Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                IsNoteInternal = table.Column<bool>(type: "boolean", nullable: false),
                ProposedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ProposedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReplacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_item_proposals", x => x.Id);
                table.ForeignKey(
                    name: "FK_item_proposals_section_items_SectionItemId",
                    column: x => x.SectionItemId,
                    principalSchema: "diagnosis",
                    principalTable: "section_items",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_item_proposals_one_current",
            schema: "diagnosis",
            table: "item_proposals",
            column: "SectionItemId",
            unique: true,
            filter: "\"ReplacedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "item_proposals",
            schema: "diagnosis");

        migrationBuilder.DropColumn(
            name: "WeakPointLineOverride",
            schema: "diagnosis",
            table: "educational_diagnoses");
    }
}
