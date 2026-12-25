using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261225162201_SessionLastActivity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LastActivityAt",
            schema: "identity",
            table: "user_sessions",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

        // The last refresh is the best that is known of the sessions that are open now.
        migrationBuilder.Sql("UPDATE identity.user_sessions SET \"LastActivityAt\" = \"LastSeenAt\";");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LastActivityAt",
            schema: "identity",
            table: "user_sessions");
    }
}
