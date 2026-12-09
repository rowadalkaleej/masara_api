using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261209130648_OneOrganization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_definitions_parent",
            schema: "catalog",
            table: "definitions");

        migrationBuilder.DropIndex(
            name: "ux_definitions_code",
            schema: "catalog",
            table: "definitions");

        migrationBuilder.DropPrimaryKey(
            name: "PK_definition_seed_markers",
            schema: "catalog",
            table: "definition_seed_markers");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "catalog",
            table: "definitions");

        migrationBuilder.DropColumn(
            name: "CompanyId",
            schema: "catalog",
            table: "definition_seed_markers");

        migrationBuilder.AddPrimaryKey(
            name: "PK_definition_seed_markers",
            schema: "catalog",
            table: "definition_seed_markers",
            columns: new[] { "Type", "Code" });

        migrationBuilder.CreateIndex(
            name: "ix_definitions_parent",
            schema: "catalog",
            table: "definitions",
            columns: new[] { "Type", "ParentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "ux_definitions_code",
            schema: "catalog",
            table: "definitions",
            columns: new[] { "Type", "Code" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_definitions_parent",
            schema: "catalog",
            table: "definitions");

        migrationBuilder.DropIndex(
            name: "ux_definitions_code",
            schema: "catalog",
            table: "definitions");

        migrationBuilder.DropPrimaryKey(
            name: "PK_definition_seed_markers",
            schema: "catalog",
            table: "definition_seed_markers");

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "catalog",
            table: "definitions",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            schema: "catalog",
            table: "definition_seed_markers",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddPrimaryKey(
            name: "PK_definition_seed_markers",
            schema: "catalog",
            table: "definition_seed_markers",
            columns: new[] { "CompanyId", "Type", "Code" });

        migrationBuilder.CreateIndex(
            name: "ix_definitions_parent",
            schema: "catalog",
            table: "definitions",
            columns: new[] { "CompanyId", "Type", "ParentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "ux_definitions_code",
            schema: "catalog",
            table: "definitions",
            columns: new[] { "CompanyId", "Type", "Code" },
            unique: true);
    }
}
