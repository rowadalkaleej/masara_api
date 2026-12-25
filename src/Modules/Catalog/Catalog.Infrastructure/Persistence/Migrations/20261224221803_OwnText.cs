using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224221803_OwnText : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "own_text_objectives",
            schema: "catalog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                SkillItemId = table.Column<Guid>(type: "uuid", nullable: false),
                PerformanceAr = table.Column<string>(type: "text", nullable: true),
                PerformanceEn = table.Column<string>(type: "text", nullable: true),
                ConditionAr = table.Column<string>(type: "text", nullable: true),
                ConditionEn = table.Column<string>(type: "text", nullable: true),
                CriterionAr = table.Column<string>(type: "text", nullable: true),
                CriterionEn = table.Column<string>(type: "text", nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Decision = table.Column<short>(type: "smallint", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_own_text_objectives", x => x.Id);
                table.ForeignKey(
                    name: "FK_own_text_objectives_definitions_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_own_text_objectives_definitions_SkillItemId",
                    column: x => x.SkillItemId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_own_text_objectives_ObjectiveId",
            schema: "catalog",
            table: "own_text_objectives",
            column: "ObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_own_text_objectives_SkillItemId",
            schema: "catalog",
            table: "own_text_objectives",
            column: "SkillItemId");

        migrationBuilder.CreateIndex(
            name: "ix_own_text_objectives_waiting",
            schema: "catalog",
            table: "own_text_objectives",
            column: "ApprovedAt",
            filter: "\"Decision\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "own_text_objectives",
            schema: "catalog");
    }
}
