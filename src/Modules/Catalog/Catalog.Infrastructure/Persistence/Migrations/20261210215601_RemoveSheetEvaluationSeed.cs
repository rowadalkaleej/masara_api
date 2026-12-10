using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// Diagnosis revision 2 (plans/diagnosis/revision-2.md, C3/C4, Q4): the evaluation items copied from the school's
/// IEP sheet (skill areas <c>EVH-…</c>, skills <c>EV-…</c>) and the sheet's word scales WMG-3 and DEF-3 are removed
/// with their links, revisions and seed markers. They were seeded only by the unreleased first Diagnosis build; the
/// standard items (<c>EVA-…</c>, <c>EVS-…</c>) replace them.
/// </summary>
internal partial class _20261210215601_RemoveSheetEvaluationSeed : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TEMP TABLE sheet_definitions ON COMMIT DROP AS
            SELECT "Id", "Type", "Code" FROM catalog.definitions
            WHERE ("Type" = 'catalog.evaluation_scale' AND "Code" IN ('WMG-3', 'DEF-3'))
               OR ("Type" = 'catalog.skill_category' AND "Code" LIKE 'EVH-%')
               OR ("Type" = 'catalog.skill' AND "Code" LIKE 'EV-%');
        DELETE FROM catalog.definition_links WHERE "SourceId" IN (SELECT "Id" FROM sheet_definitions) OR "TargetId" IN (SELECT "Id" FROM sheet_definitions);
        DELETE FROM catalog.definition_revisions WHERE "DefinitionId" IN (SELECT "Id" FROM sheet_definitions);
        DELETE FROM catalog.definitions WHERE "Id" IN (SELECT "Id" FROM sheet_definitions WHERE "Type" = 'catalog.skill');
        DELETE FROM catalog.definitions WHERE "Id" IN (SELECT "Id" FROM sheet_definitions);
        DELETE FROM catalog.definition_seed_markers m
            WHERE (m."Type" = 'catalog.evaluation_scale' AND m."Code" IN ('WMG-3', 'DEF-3'))
               OR (m."Type" = 'catalog.skill_category' AND m."Code" LIKE 'EVH-%')
               OR (m."Type" = 'catalog.skill' AND m."Code" LIKE 'EV-%');
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removed seed data is not restored.
    }
}
