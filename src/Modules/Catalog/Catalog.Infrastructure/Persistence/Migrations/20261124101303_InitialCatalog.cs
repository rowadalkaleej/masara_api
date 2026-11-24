using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261124101303_InitialCatalog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "catalog");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:btree_gist", ",,")
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

        migrationBuilder.CreateTable(
            name: "branch_services",
            schema: "catalog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<short>(type: "smallint", nullable: false),
                DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                UnavailableUntil = table.Column<DateOnly>(type: "date", nullable: true),
                NoteAr = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                NoteEn = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_branch_services", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "definition_links",
            schema: "catalog",
            columns: table => new
            {
                SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                TargetType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definition_links", x => new { x.SourceId, x.Name, x.TargetId });
            });

        migrationBuilder.CreateTable(
            name: "definition_seed_markers",
            schema: "catalog",
            columns: table => new
            {
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                SeededAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definition_seed_markers", x => new { x.CompanyId, x.Type, x.Code });
            });

        migrationBuilder.CreateTable(
            name: "definitions",
            schema: "catalog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DescriptionAr = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                DescriptionEn = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                Sequence = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false),
                Attributes = table.Column<string>(type: "jsonb", nullable: false),
                Links = table.Column<string>(type: "jsonb", nullable: false),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                Revision = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definitions", x => x.Id);
                table.CheckConstraint("ck_definitions_code", "\"Code\" ~ '^[A-Z0-9_-]{2,30}$'");
                table.CheckConstraint("ck_definitions_status", "\"Status\" IN (0, 1)");
                table.ForeignKey(
                    name: "FK_definitions_definitions_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "definition_revisions",
            schema: "catalog",
            columns: table => new
            {
                DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                Content = table.Column<string>(type: "jsonb", nullable: false),
                ChangeNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_definition_revisions", x => new { x.DefinitionId, x.Revision });
                table.ForeignKey(
                    name: "FK_definition_revisions_definitions_DefinitionId",
                    column: x => x.DefinitionId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_branch_services_BranchId_Kind_DefinitionId",
            schema: "catalog",
            table: "branch_services",
            columns: new[] { "BranchId", "Kind", "DefinitionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_branch_services_Kind_DefinitionId",
            schema: "catalog",
            table: "branch_services",
            columns: new[] { "Kind", "DefinitionId" });

        migrationBuilder.CreateIndex(
            name: "ix_definition_links_target",
            schema: "catalog",
            table: "definition_links",
            column: "TargetId");

        migrationBuilder.CreateIndex(
            name: "ix_definitions_attributes",
            schema: "catalog",
            table: "definitions",
            column: "Attributes")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "ix_definitions_parent",
            schema: "catalog",
            table: "definitions",
            columns: new[] { "CompanyId", "Type", "ParentId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "ix_definitions_parent_id",
            schema: "catalog",
            table: "definitions",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "ux_definitions_code",
            schema: "catalog",
            table: "definitions",
            columns: new[] { "CompanyId", "Type", "Code" },
            unique: true);

        // Search over large lists (skills): trigram indexes on both names.
        migrationBuilder.Sql("CREATE INDEX ix_definitions_names_trgm ON catalog.definitions USING gin (\"NameAr\" gin_trgm_ops, \"NameEn\" gin_trgm_ops);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "branch_services",
            schema: "catalog");

        migrationBuilder.DropTable(
            name: "definition_links",
            schema: "catalog");

        migrationBuilder.DropTable(
            name: "definition_revisions",
            schema: "catalog");

        migrationBuilder.DropTable(
            name: "definition_seed_markers",
            schema: "catalog");

        migrationBuilder.DropTable(
            name: "definitions",
            schema: "catalog");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,")
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
