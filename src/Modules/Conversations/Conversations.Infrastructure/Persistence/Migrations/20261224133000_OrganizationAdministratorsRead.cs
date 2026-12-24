using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224133000_OrganizationAdministratorsRead : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The Questions there are get what a new one is opened with: the Organization Administrators, third, who read (1),
        // read the audit (2) and see nothing of who is there (0). They are told in-app (1), if they ever are.
        migrationBuilder.Sql("""
            INSERT INTO conversations.participants ("Id", "ConversationId", "Position", "Source", "Permission", "Notification", "Moderation", "Visibility")
            SELECT gen_random_uuid(), "Id", 2, 'organization_administrators', 1, 1, 2, 0
            FROM conversations.conversations;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM conversations.participants WHERE "Source" = 'organization_administrators';
            """);
    }
}
