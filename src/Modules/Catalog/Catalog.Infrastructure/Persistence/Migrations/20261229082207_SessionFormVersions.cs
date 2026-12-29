using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>The published versions of the session forms. Until now a form was asked as it was saved, so what each has now is its version 1, published by the
/// system at the moment of the upgrade, and the running IEPs go on asking it. The Iep module gives them that version.</summary>
internal partial class _20261229082207_SessionFormVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "session_form_versions",
            schema: "catalog",
            columns: table => new
            {
                SessionFormId = table.Column<Guid>(type: "uuid", nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Content = table.Column<string>(type: "jsonb", nullable: false),
                ReachesRunningIeps = table.Column<bool>(type: "boolean", nullable: false),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PublishedBy = table.Column<Guid>(type: "uuid", nullable: true),
                AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AppliedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_session_form_versions", x => new { x.SessionFormId, x.Number });
                table.ForeignKey(
                    name: "FK_session_form_versions_definitions_SessionFormId",
                    column: x => x.SessionFormId,
                    principalSchema: "catalog",
                    principalTable: "definitions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.Sql("""
            INSERT INTO catalog.session_form_versions ("SessionFormId", "Number", "Content", "ReachesRunningIeps", "PublishedAt")
                SELECT "Id", 1,
                    jsonb_build_object(
                        'questions', COALESCE("Attributes" -> 'questions', '[]'::jsonb),
                        'requiredAttachments', COALESCE("Attributes" -> 'requiredAttachments', '[]'::jsonb)),
                    true, now()
                FROM catalog.definitions WHERE "Type" = 'catalog.session_form';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "session_form_versions",
            schema: "catalog");
    }
}
