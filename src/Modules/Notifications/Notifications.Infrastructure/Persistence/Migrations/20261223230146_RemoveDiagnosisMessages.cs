using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261223230146_RemoveDiagnosisMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The first Diagnosis design was retired (masara_docs issue 57): its templates go, and so do the
        // notifications already sent, whose links open screens that no longer exist (their deliveries cascade).
        migrationBuilder.Sql("""
            DELETE FROM notifications.notifications WHERE "TemplateKey" LIKE 'diagnosis.%';
            DELETE FROM notifications.templates WHERE "Key" LIKE 'diagnosis.%';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The removed rows are not restored: nothing sends these messages any more.
    }
}
