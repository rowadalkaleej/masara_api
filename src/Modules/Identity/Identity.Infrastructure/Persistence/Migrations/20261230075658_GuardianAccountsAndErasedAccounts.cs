using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261230075658_GuardianAccountsAndErasedAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "MadeForGuardian",
            schema: "identity",
            table: "users",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        // The audit log says by which page an account was made, and is kept without a limit. An erasure clears a path with the id of the student, and
        // leaves the method, which an account made by a seeder does not have. The security event says it too, until it is pruned.
        migrationBuilder.Sql("""
            UPDATE identity.users u SET "MadeForGuardian" = true
            WHERE EXISTS (SELECT 1 FROM shared.audit_logs a
                    WHERE a.entity_name = 'ApplicationUser' AND a.entity_id = u."Id"::text AND a.action = 1
                        AND (a.request_path ILIKE '/api/v1/students%' OR a.request_path IS NULL AND a.request_method IS NOT NULL))
                OR EXISTS (SELECT 1 FROM identity.security_events e
                    WHERE e."TargetUserId" = u."Id" AND e."Type" = 'UserCreated' AND e."Details" ->> 'parent' = 'true');
            """);

        migrationBuilder.CreateTable(
            name: "erased_accounts",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ErasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_erased_accounts", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "erased_accounts",
            schema: "identity");

        migrationBuilder.DropColumn(
            name: "MadeForGuardian",
            schema: "identity",
            table: "users");
    }
}
