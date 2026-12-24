using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// The evaluation items of the first Diagnosis design (skill areas <c>EVA-*</c>, skills <c>EVS-*</c>) go with it.
/// Exactly the rows the removed seed created: its codes, listed, on rows with no creator, so a definition an
/// administrator made under one of these codes stays. An area the school has put its own skills under stays too.
/// Links, their mirror on the source definition, revisions and seed markers follow.
/// </summary>
internal partial class _20261224043537_RemoveEvaluationMetricSeed : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TEMP TABLE retired_codes ("Type" text, "Code" text) ON COMMIT DROP;
        INSERT INTO retired_codes VALUES
            ('catalog.skill_category', 'EVA-COG-CON'), ('catalog.skill_category', 'EVA-COG-ATT'), ('catalog.skill_category', 'EVA-RL-UND'),
            ('catalog.skill_category', 'EVA-EL-LANG'), ('catalog.skill_category', 'EVA-EL-SPCH'), ('catalog.skill_category', 'EVA-FC-USE'),
            ('catalog.skill_category', 'EVA-SOC-INT'), ('catalog.skill_category', 'EVA-SOC-PLAY'), ('catalog.skill_category', 'EVA-EMO-REG'),
            ('catalog.skill_category', 'EVA-BEH-CLS'), ('catalog.skill_category', 'EVA-FM-HAND'), ('catalog.skill_category', 'EVA-FM-PRE'),
            ('catalog.skill_category', 'EVA-GM-MOB'), ('catalog.skill_category', 'EVA-GM-BAL'), ('catalog.skill_category', 'EVA-GM-BALL'),
            ('catalog.skill_category', 'EVA-ADP-SELF'), ('catalog.skill_category', 'EVA-ADP-SAFE'), ('catalog.skill_category', 'EVA-SNS-RESP'),
            ('catalog.skill_category', 'EVA-SNS-VIS'), ('catalog.skill_category', 'EVA-SNS-HEAR'), ('catalog.skill_category', 'EVA-ACD-READ'),
            ('catalog.skill_category', 'EVA-ACD-WRIT'), ('catalog.skill_category', 'EVA-ACD-MATH'), ('catalog.skill_category', 'EVA-VOC-WORK'),
            ('catalog.skill', 'EVS-MATCH'), ('catalog.skill', 'EVS-SORT'), ('catalog.skill', 'EVS-ATTN5'),
            ('catalog.skill', 'EVS-RECALL3'), ('catalog.skill', 'EVS-PUZZ4'), ('catalog.skill', 'EVS-NAME'),
            ('catalog.skill', 'EVS-INS1'), ('catalog.skill', 'EVS-INS2'), ('catalog.skill', 'EVS-POINT'),
            ('catalog.skill', 'EVS-WHQ'), ('catalog.skill', 'EVS-NAMEO'), ('catalog.skill', 'EVS-SENT3'),
            ('catalog.skill', 'EVS-SOUNDS'), ('catalog.skill', 'EVS-DESC'), ('catalog.skill', 'EVS-REQ'),
            ('catalog.skill', 'EVS-NEEDS'), ('catalog.skill', 'EVS-REFUSE'), ('catalog.skill', 'EVS-EYE'),
            ('catalog.skill', 'EVS-TURN'), ('catalog.skill', 'EVS-JOIN'), ('catalog.skill', 'EVS-GREET'),
            ('catalog.skill', 'EVS-IMIT'), ('catalog.skill', 'EVS-FEEL'), ('catalog.skill', 'EVS-CALM'),
            ('catalog.skill', 'EVS-CHANGE'), ('catalog.skill', 'EVS-SEAT'), ('catalog.skill', 'EVS-RULES'),
            ('catalog.skill', 'EVS-WAIT'), ('catalog.skill', 'EVS-EPIS'), ('catalog.skill', 'EVS-GRASP'),
            ('catalog.skill', 'EVS-COPY'), ('catalog.skill', 'EVS-CUT'), ('catalog.skill', 'EVS-SMALL'),
            ('catalog.skill', 'EVS-WALK10'), ('catalog.skill', 'EVS-STAIRS'), ('catalog.skill', 'EVS-FOOT1'),
            ('catalog.skill', 'EVS-BALL'), ('catalog.skill', 'EVS-POSTURE'), ('catalog.skill', 'EVS-TOILET'),
            ('catalog.skill', 'EVS-FEED'), ('catalog.skill', 'EVS-DRESS'), ('catalog.skill', 'EVS-WASH'),
            ('catalog.skill', 'EVS-DANGER'), ('catalog.skill', 'EVS-TOLER'), ('catalog.skill', 'EVS-TRACK'),
            ('catalog.skill', 'EVS-MESSY'), ('catalog.skill', 'EVS-READWD'), ('catalog.skill', 'EVS-RCOMP'),
            ('catalog.skill', 'EVS-WRITE'), ('catalog.skill', 'EVS-NUM20'), ('catalog.skill', 'EVS-ADD10'),
            ('catalog.skill', 'EVS-WPM'), ('catalog.skill', 'EVS-TASK3'), ('catalog.skill', 'EVS-ORG'),
            ('catalog.skill', 'EVS-INIT'), ('catalog.skill', 'EVS-JATT'), ('catalog.skill', 'EVS-REP'),
            ('catalog.skill', 'EVS-COLOUR'), ('catalog.skill', 'EVS-OWNNAME'), ('catalog.skill', 'EVS-SIGNS'),
            ('catalog.skill', 'EVS-LSND'), ('catalog.skill', 'EVS-SPELL'), ('catalog.skill', 'EVS-ORGW'),
            ('catalog.skill', 'EVS-PLACE'), ('catalog.skill', 'EVS-FACTS'), ('catalog.skill', 'EVS-WORDP'),
            ('catalog.skill', 'EVS-ONTASK'), ('catalog.skill', 'EVS-FINISH'), ('catalog.skill', 'EVS-IMPULSE'),
            ('catalog.skill', 'EVS-FLUENT'), ('catalog.skill', 'EVS-INTEL'), ('catalog.skill', 'EVS-CTURN'),
            ('catalog.skill', 'EVS-DETECT'), ('catalog.skill', 'EVS-DISCRIM'), ('catalog.skill', 'EVS-AUDWD'),
            ('catalog.skill', 'EVS-SIGNLANG'), ('catalog.skill', 'EVS-LIPREAD'), ('catalog.skill', 'EVS-AIDCARE'),
            ('catalog.skill', 'EVS-BRAILLE'), ('catalog.skill', 'EVS-TOUCHID'), ('catalog.skill', 'EVS-OM'),
            ('catalog.skill', 'EVS-CANE'), ('catalog.skill', 'EVS-SIT'), ('catalog.skill', 'EVS-TRANSFER'),
            ('catalog.skill', 'EVS-ADTOOL'), ('catalog.skill', 'EVS-ACCEPTC'), ('catalog.skill', 'EVS-COOP');
        CREATE TEMP TABLE retired_definitions ON COMMIT DROP AS
            SELECT d."Id" FROM catalog.definitions d JOIN retired_codes c ON c."Type" = d."Type" AND c."Code" = d."Code"
            WHERE d."CreatedBy" IS NULL;

        -- Children first: each pass deletes the rows that have nothing under them any more. Revisions cascade.
        DO $$
        BEGIN
            LOOP
                DELETE FROM catalog.definitions d
                    WHERE d."Id" IN (SELECT "Id" FROM retired_definitions)
                      AND NOT EXISTS (SELECT 1 FROM catalog.definitions child WHERE child."ParentId" = d."Id");
                EXIT WHEN NOT FOUND;
            END LOOP;
        END $$;
        DELETE FROM retired_definitions WHERE "Id" IN (SELECT "Id" FROM catalog.definitions);

        CREATE TEMP TABLE affected_sources ON COMMIT DROP AS
            SELECT DISTINCT "SourceId" FROM catalog.definition_links WHERE "TargetId" IN (SELECT "Id" FROM retired_definitions);
        DELETE FROM catalog.definition_links
            WHERE "SourceId" IN (SELECT "Id" FROM retired_definitions) OR "TargetId" IN (SELECT "Id" FROM retired_definitions);

        -- The mirror is built from the link rows, as the definition engine does it.
        UPDATE catalog.definitions d
            SET "Links" = (
                SELECT coalesce(jsonb_object_agg(link."Name", link.targets), '{}'::jsonb)
                FROM (SELECT "Name", jsonb_agg("TargetId" ORDER BY "TargetId") AS targets FROM catalog.definition_links
                      WHERE "SourceId" = d."Id" AND NOT starts_with("Name", 'attr:') GROUP BY "Name") link)
            WHERE d."Id" IN (SELECT "SourceId" FROM affected_sources);
        DELETE FROM catalog.definition_seed_markers m USING retired_codes c WHERE c."Type" = m."Type" AND c."Code" = m."Code";
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removed seed data is not restored.
    }
}
