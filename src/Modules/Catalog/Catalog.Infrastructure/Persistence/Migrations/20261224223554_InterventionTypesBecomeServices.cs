using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// The services list replaces the intervention types list: every intervention type becomes a service with the same id,
/// code, names, state and review mark, so the plan types, assistive tools and branch services that use it keep it. The
/// delivery method is the mode, and a default that was never given gets the seed's (45 minutes, 2 a week). A service has
/// no objectives, domains or specializations: they go. The seed markers follow, so the seed adds none of them again.
/// </summary>
internal partial class _20261224223554_InterventionTypesBecomeServices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE catalog.definitions
            SET "Type" = 'catalog.service', "Links" = '{}',
                "Attributes" = jsonb_build_object('mode', coalesce("Attributes"->'deliveryMethod', '"Both"'::jsonb),
                    'sessionMinutes', coalesce("Attributes"->'sessionMinutes', '45'::jsonb), 'sessionsPerWeek', 2)
            WHERE "Type" = 'catalog.intervention_type';
        DELETE FROM catalog.definition_links WHERE "SourceType" = 'catalog.intervention_type';
        UPDATE catalog.definition_links SET "TargetType" = 'catalog.service' WHERE "TargetType" = 'catalog.intervention_type';
        UPDATE catalog.definition_seed_markers SET "Type" = 'catalog.service' WHERE "Type" = 'catalog.intervention_type';
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The services are not turned back: what an intervention type had more is gone.
    }
}
