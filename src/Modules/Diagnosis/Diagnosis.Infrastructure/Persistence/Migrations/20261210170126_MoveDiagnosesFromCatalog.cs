using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261210170126_MoveDiagnosesFromCatalog : Migration
{
    /// <summary>The data move (also run by the migration test on rows written after the schema exists).</summary>
    internal const string Sql = """
        INSERT INTO diagnosis.diagnosis_categories
            ("Id", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "ParentId", "Sequence", "IsActive", "ReviewedAt", "ReviewedBy", "CreatedAt")
        SELECT d."Id", d."Code", d."NameAr", d."NameEn", d."DescriptionAr", d."DescriptionEn", d."ParentId", d."Sequence", d."Status" = 0,
               d."ReviewedAt", d."ReviewedBy", d."CreatedAt"
        FROM catalog.definitions d
        WHERE d."Type" = 'catalog.diagnosis_category'
        ON CONFLICT DO NOTHING;

        INSERT INTO diagnosis.diagnoses
            ("Id", "CategoryId", "Code", "NameAr", "NameEn", "DescriptionAr", "DescriptionEn", "IsFormal", "IsComposite", "IsActive", "Sequence",
             "ReviewedAt", "ReviewedBy", "CreatedAt", "Codes", "Subtypes", "Scales", "Fields")
        SELECT d."Id", d."ParentId", d."Code", d."NameAr", d."NameEn", d."DescriptionAr", d."DescriptionEn", TRUE, FALSE, d."Status" = 0, d."Sequence",
               d."ReviewedAt", d."ReviewedBy", d."CreatedAt",
               CASE WHEN COALESCE(d."Attributes" ->> 'classificationSystem', 'None') <> 'None' AND d."Attributes" ->> 'classificationCode' IS NOT NULL
                    THEN jsonb_build_array(jsonb_strip_nulls(jsonb_build_object(
                        'system', d."Attributes" ->> 'classificationSystem',
                        'code', d."Attributes" ->> 'classificationCode',
                        'systemOther', d."Attributes" ->> 'classificationSystemOther')))
                    ELSE '[]'::jsonb END,
               '[]'::jsonb, '[]'::jsonb, '[]'::jsonb
        FROM catalog.definitions d
        WHERE d."Type" = 'catalog.diagnosis' AND d."ParentId" IS NOT NULL
        ON CONFLICT DO NOTHING;

        UPDATE shared.audit_logs a
        SET module = 'diagnosis', entity_name = CASE d."Type" WHEN 'catalog.diagnosis' THEN 'DiagnosisDefinition' ELSE 'DiagnosisCategory' END
        FROM catalog.definitions d
        WHERE d."Type" IN ('catalog.diagnosis', 'catalog.diagnosis_category') AND a.module = 'catalog' AND a.entity_id = d."Id"::text;

        DELETE FROM catalog.definition_links l
        USING catalog.definitions d
        WHERE d."Type" IN ('catalog.diagnosis', 'catalog.diagnosis_category') AND (l."SourceId" = d."Id" OR l."TargetId" = d."Id");
        DELETE FROM catalog.definition_revisions r
        USING catalog.definitions d
        WHERE d."Type" IN ('catalog.diagnosis', 'catalog.diagnosis_category') AND r."DefinitionId" = d."Id";
        DELETE FROM catalog.definitions WHERE "Type" = 'catalog.diagnosis';
        DELETE FROM catalog.definitions WHERE "Type" = 'catalog.diagnosis_category';
        DELETE FROM catalog.definition_seed_markers WHERE "Type" IN ('catalog.diagnosis', 'catalog.diagnosis_category');

        INSERT INTO identity.role_permissions ("RoleId", "PermissionCode")
        SELECT "RoleId", 'diagnosis.definitions.manage' FROM identity.role_permissions WHERE "PermissionCode" = 'catalog.diagnoses.manage'
        ON CONFLICT DO NOTHING;
        DELETE FROM identity.role_permissions WHERE "PermissionCode" = 'catalog.diagnoses.manage';
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Plan A2: diagnosis categories and diagnoses move from the generic Catalog definitions to dedicated tables
        // with the same ids; their audit history follows them; roles that managed them in the Catalog manage them here.
        // Idempotent: rows already moved are skipped, and the Catalog rows are gone after the first run.
        migrationBuilder.Sql(Sql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // One way: the Catalog no longer has the diagnosis types.
    }
}
