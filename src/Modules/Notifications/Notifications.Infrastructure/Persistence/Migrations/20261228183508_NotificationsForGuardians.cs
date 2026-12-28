using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <summary>In which role somebody was told. The rows from before do not say it: those that can be of a guardian count as such, so that nothing a guardian was told
/// stays in sight.</summary>
internal partial class _20261228183508_NotificationsForGuardians : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsForGuardian",
            schema: "notifications",
            table: "notifications",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.Sql("""
            UPDATE notifications.notifications SET "IsForGuardian" = true
            WHERE "Link" LIKE '/my-children%' OR "TemplateKey" IN ('conversations.message_posted', 'conversations.activity_request');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsForGuardian",
            schema: "notifications",
            table: "notifications");
    }
}
