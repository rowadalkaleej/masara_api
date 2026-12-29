using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notifications.Infrastructure.Persistence.Migrations;

/// <summary>Nobody switches a template off, so one that was switched off sends again.</summary>
internal partial class _20261229053947_EveryTemplateSends : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsActive",
            schema: "notifications",
            table: "templates");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsActive",
            schema: "notifications",
            table: "templates",
            type: "boolean",
            nullable: false,
            defaultValue: true);
    }
}
