using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Conversations.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261224190500_BranchReadersRead : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The Questions there are get what a new one is opened with: the branch readers, fourth, who read (1), moderate
        // nothing (0) and see nothing of who is there (0). They are told in-app (1), if they ever are.
        migrationBuilder.Sql("""
            INSERT INTO conversations.participants ("Id", "ConversationId", "Position", "Source", "Permission", "Notification", "Moderation", "Visibility")
            SELECT gen_random_uuid(), "Id", 3, 'branch_readers', 1, 1, 0, 0
            FROM conversations.conversations;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM conversations.participants WHERE "Source" = 'branch_readers';
            """);
    }
}
