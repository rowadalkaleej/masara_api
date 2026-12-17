using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261217091813_RemoveDiagnosisTemplates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Diagnosis v2 step 1 (database.md §3, M4): the old Diagnosis messages (evaluation sections, suspected
        // diagnoses, re-evaluation reminders, parent questionnaires) no longer exist. Their templates go, and so do
        // the notifications sent with them (they link to removed screens); deliveries go with their notification.
        migrationBuilder.Sql("""
            DELETE FROM notifications.templates WHERE "Key" LIKE 'diagnosis.%';
            DELETE FROM notifications.notifications WHERE "TemplateKey" LIKE 'diagnosis.%';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to restore: the messages no longer exist.
    }
}
