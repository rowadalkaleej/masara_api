using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228160238_BackupDayOfErasureMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "BackupExpiresOn",
            schema: "students",
            table: "erasure_messages",
            type: "date",
            nullable: true);

        // Those of an approval (3) that still wait to be sent, for at most a day. In the time zone that the organization starts with: the one of the branch is a
        // setting, which is another module's table, and the student who leads to the branch can be gone.
        migrationBuilder.Sql("""
            UPDATE students.erasure_messages SET "BackupExpiresOn" = ("CreatedAt" AT TIME ZONE 'Asia/Riyadh')::date + 90 WHERE "Type" = 3;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BackupExpiresOn",
            schema: "students",
            table: "erasure_messages");
    }
}
