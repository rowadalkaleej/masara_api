using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <summary>The default text said that the file is gone, and it is kept.</summary>
internal partial class _20261229062116_AcceptedRemovalHidesTheFile : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The seeder leaves a template that is there as it is. A text in the school's own words stays.
        migrationBuilder.Sql("""
            UPDATE notifications.templates SET "BodyAr" = 'قُبل حذف الملف الذي اقترحتم حذفه من جلسة في الخطة التربوية الفردية للطالب {student}. أُخفي الملف من الجلسة، ويبقى محفوظًا في سجلها.'
            WHERE "Key" = 'iep.file_removal_accepted'
                AND "BodyAr" = 'قُبل حذف الملف الذي اقترحتم حذفه من جلسة في الخطة التربوية الفردية للطالب {student}، وحُذف الملف.';
            UPDATE notifications.templates SET "BodyEn" = 'Your proposal to remove a file of a session in the IEP of {student} was accepted. The file is hidden from the session and kept in its history.'
            WHERE "Key" = 'iep.file_removal_accepted'
                AND "BodyEn" = 'Your proposal to remove a file of a session in the IEP of {student} was accepted. The file is gone.';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE notifications.templates SET "BodyAr" = 'قُبل حذف الملف الذي اقترحتم حذفه من جلسة في الخطة التربوية الفردية للطالب {student}، وحُذف الملف.'
            WHERE "Key" = 'iep.file_removal_accepted'
                AND "BodyAr" = 'قُبل حذف الملف الذي اقترحتم حذفه من جلسة في الخطة التربوية الفردية للطالب {student}. أُخفي الملف من الجلسة، ويبقى محفوظًا في سجلها.';
            UPDATE notifications.templates SET "BodyEn" = 'Your proposal to remove a file of a session in the IEP of {student} was accepted. The file is gone.'
            WHERE "Key" = 'iep.file_removal_accepted'
                AND "BodyEn" = 'Your proposal to remove a file of a session in the IEP of {student} was accepted. The file is hidden from the session and kept in its history.';
            """);
    }
}
