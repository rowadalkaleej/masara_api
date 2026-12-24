using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Diagnosis.Infrastructure.Persistence.Migrations;

/// <summary>
/// The first Diagnosis design is replaced, not migrated (masara_docs issue 57): its migrations are gone from the
/// module, and this one drops every table they created. A database that ran them loses the tables; a new one never
/// had them, so each drop is <c>IF EXISTS</c>. Both end with an empty <c>diagnosis</c> schema, except that a database
/// that had the attachments table keeps their storage keys in <c>retired_files</c> until <c>RetiredFilesJob</c> has
/// deleted the files. That table is not in the model: the job drops it, and a new database never has it.
/// </summary>
internal partial class _20261223230138_RetireOldDiagnosis : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "diagnosis");

        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF to_regclass('diagnosis.student_diagnosis_attachments') IS NOT NULL THEN
                    CREATE TABLE diagnosis.retired_files AS
                        SELECT DISTINCT "StorageKey" FROM diagnosis.student_diagnosis_attachments;
                END IF;
            END $$;
            """);

        // One statement, so the foreign keys between these tables do not dictate an order. No CASCADE: nothing
        // outside the list refers to them, and the migration should fail rather than drop something unexpected.
        migrationBuilder.Sql("""
            DROP TABLE IF EXISTS
                diagnosis.assessment_instruments,
                diagnosis.care_team_members,
                diagnosis.diagnoses,
                diagnosis.diagnosis_categories,
                diagnosis.diagnosis_codes,
                diagnosis.diagnosis_metrics,
                diagnosis.diagnosis_report_field_options,
                diagnosis.diagnosis_report_fields,
                diagnosis.diagnosis_severity_levels,
                diagnosis.diagnosis_severity_scales,
                diagnosis.diagnosis_subtypes,
                diagnosis.disability_profiles,
                diagnosis.disciplines,
                diagnosis.domain_disciplines,
                diagnosis.evaluation_item_answers,
                diagnosis.evaluation_item_sources,
                diagnosis.evaluation_items,
                diagnosis.evaluation_rating_levels,
                diagnosis.evaluation_sections,
                diagnosis.evaluation_types,
                diagnosis.evaluations,
                diagnosis.noor_categories,
                diagnosis.rating_levels,
                diagnosis.rating_settings,
                diagnosis.seed_markers,
                diagnosis.student_diagnoses,
                diagnosis.student_diagnosis_attachments,
                diagnosis.student_diagnosis_field_value_options,
                diagnosis.student_diagnosis_field_values,
                diagnosis.student_diagnosis_history,
                diagnosis.student_diagnosis_parts,
                diagnosis.student_diagnosis_severities,
                diagnosis.student_diagnosis_subtypes,
                diagnosis.student_diagnosis_tests;
            """);

        // Undelivered events of the removed types would be retried for hours and then dead-lettered.
        migrationBuilder.Sql("""
            DELETE FROM shared.outbox_messages WHERE processed_utc IS NULL AND type LIKE 'Diagnosis.Contracts.%';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // One way: the old tables belong to code that no longer exists.
    }
}
