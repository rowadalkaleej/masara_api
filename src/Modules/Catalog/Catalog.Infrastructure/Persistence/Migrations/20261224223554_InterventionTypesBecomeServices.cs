using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// The services list replaces the intervention types list: every intervention type becomes a service with the same id,
/// code, names, state and review mark, so the plan types, assistive tools and branch services that use it keep it. The
/// delivery method is the mode, and a default that was never given gets the seed's (45 minutes, 2 a week). A service has
/// no objectives, domains or specializations: they go, and the text of the objectives goes to the description of its
/// language, after what is there. What is above the 2000 characters of a description is cut off. The seed markers follow,
/// so the seed adds none of them again.
/// </summary>
internal partial class _20261224223554_InterventionTypesBecomeServices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE catalog.definitions
            SET "Type" = 'catalog.service', "Links" = '{}',
                "DescriptionAr" = CASE WHEN btrim(coalesce("Attributes"->'objectives'->>'ar', '')) = '' THEN "DescriptionAr" ELSE
                    left(concat_ws(E'\n\n', nullif(btrim("DescriptionAr"), ''), btrim("Attributes"->'objectives'->>'ar')), 2000) END,
                "DescriptionEn" = CASE WHEN btrim(coalesce("Attributes"->'objectives'->>'en', '')) = '' THEN "DescriptionEn" ELSE
                    left(concat_ws(E'\n\n', nullif(btrim("DescriptionEn"), ''), btrim("Attributes"->'objectives'->>'en')), 2000) END,
                "Attributes" = jsonb_build_object('mode', coalesce("Attributes"->'deliveryMethod', '"Both"'::jsonb),
                    'sessionMinutes', coalesce("Attributes"->'sessionMinutes', '45'::jsonb), 'sessionsPerWeek', 2)
            WHERE "Type" = 'catalog.intervention_type';
        DELETE FROM catalog.definition_links WHERE "SourceType" = 'catalog.intervention_type';
        UPDATE catalog.definition_links SET "TargetType" = 'catalog.service' WHERE "TargetType" = 'catalog.intervention_type';
        UPDATE catalog.definition_seed_markers SET "Type" = 'catalog.service' WHERE "Type" = 'catalog.intervention_type';
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException(
        "InterventionTypesBecomeServices cannot be undone: the domains and specializations of the intervention types are gone, and a service "
        + "that was one cannot be told from a new one. Restore a backup from before the migration instead.");
}
