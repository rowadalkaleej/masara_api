using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226123729_SplitUserSignIns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "user_sign_ins",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                LastSignInAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_sign_ins", x => x.Id);
                table.ForeignKey(
                    name: "FK_user_sign_ins_users_Id",
                    column: x => x.Id,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // Every user has a row, and the lockouts and last sign-ins go along.
        migrationBuilder.Sql("""
            INSERT INTO identity.user_sign_ins ("Id", "LastSignInAt", "LockoutEnd", "AccessFailedCount")
            SELECT "Id", "LastSignInAt", "LockoutEnd", "AccessFailedCount" FROM identity.users;
            """);

        migrationBuilder.DropColumn(
            name: "AccessFailedCount",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "LastSignInAt",
            schema: "identity",
            table: "users");

        migrationBuilder.DropColumn(
            name: "LockoutEnd",
            schema: "identity",
            table: "users");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "AccessFailedCount",
            schema: "identity",
            table: "users",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LastSignInAt",
            schema: "identity",
            table: "users",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LockoutEnd",
            schema: "identity",
            table: "users",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE identity.users u
            SET "LastSignInAt" = s."LastSignInAt", "LockoutEnd" = s."LockoutEnd", "AccessFailedCount" = s."AccessFailedCount"
            FROM identity.user_sign_ins s WHERE s."Id" = u."Id";
            """);

        migrationBuilder.DropTable(
            name: "user_sign_ins",
            schema: "identity");
    }
}
