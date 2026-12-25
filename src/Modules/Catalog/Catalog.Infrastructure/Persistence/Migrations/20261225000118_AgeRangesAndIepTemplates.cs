using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225000118_AgeRangesAndIepTemplates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "Number",
            schema: "catalog",
            table: "definition_links",
            type: "bigint",
            nullable: false,
            defaultValue: 0L)
            .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

        migrationBuilder.CreateTable(
            name: "age_range_default_templates",
            schema: "catalog",
            columns: table => new
            {
                AgeRangeId = table.Column<Guid>(type: "uuid", nullable: false),
                TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                MarkedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                MarkedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_age_range_default_templates", x => x.AgeRangeId);
                table.ForeignKey(
                    name: "FK_age_range_default_templates_definitions_AgeRangeId",
                    column: x => x.AgeRangeId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_age_range_default_templates_definitions_TemplateId",
                    column: x => x.TemplateId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_age_range_default_templates_TemplateId",
            schema: "catalog",
            table: "age_range_default_templates",
            column: "TemplateId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "age_range_default_templates",
            schema: "catalog");

        migrationBuilder.DropColumn(
            name: "Number",
            schema: "catalog",
            table: "definition_links");
    }
}
