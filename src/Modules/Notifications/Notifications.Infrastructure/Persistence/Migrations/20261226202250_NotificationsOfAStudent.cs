using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <summary>For finding what a student's Supervisors were told and still waits (masara_docs issue 213).</summary>
internal partial class _20261226202250_NotificationsOfAStudent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_notifications_student_not_handled",
            schema: "notifications",
            table: "notifications",
            column: "StudentId",
            filter: "\"HandledAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_notifications_student_not_handled",
            schema: "notifications",
            table: "notifications");
    }
}
