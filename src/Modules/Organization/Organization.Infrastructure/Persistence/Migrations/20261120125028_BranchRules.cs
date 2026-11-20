using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Organization.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261120125028_BranchRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<uint>(
            name: "xmin",
            schema: "organization",
            table: "branches",
            type: "xid",
            rowVersion: true,
            nullable: false,
            defaultValue: 0u);

        migrationBuilder.CreateIndex(
            name: "ix_branches_city",
            schema: "organization",
            table: "branches",
            columns: new[] { "CompanyId", "City" });

        migrationBuilder.AddCheckConstraint(
            name: "ck_branches_code",
            schema: "organization",
            table: "branches",
            sql: "\"Code\" ~ '^[A-Z0-9-]{2,20}$'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_branches_city",
            schema: "organization",
            table: "branches");

        migrationBuilder.DropCheckConstraint(
            name: "ck_branches_code",
            schema: "organization",
            table: "branches");

        migrationBuilder.DropColumn(
            name: "xmin",
            schema: "organization",
            table: "branches");
    }
}
