using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228160242_BackupDayInErasureTexts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The seeder leaves a template that is there as it is. The sentence is added at the end, so that a text in the school's own words stays.
        migrationBuilder.Sql("""
            UPDATE notifications.templates SET
                "BodyAr" = "BodyAr" || ' تُحذف آخر نسخة احتياطية ما زالت تحتوي على البيانات المحذوفة في موعد أقصاه {backupDay}.',
                "BodyEn" = "BodyEn" || ' Backups that still hold the erased data are deleted by {backupDay} at the latest.'
            WHERE "Key" IN ('students.erasure_approved', 'students.erasure_approved_medical_kept');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE notifications.templates SET
                "BodyAr" = replace("BodyAr", ' تُحذف آخر نسخة احتياطية ما زالت تحتوي على البيانات المحذوفة في موعد أقصاه {backupDay}.', ''),
                "BodyEn" = replace("BodyEn", ' Backups that still hold the erased data are deleted by {backupDay} at the latest.', '')
            WHERE "Key" IN ('students.erasure_approved', 'students.erasure_approved_medical_kept');
            """);
    }
}
