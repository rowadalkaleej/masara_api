using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Organization.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261120130826_BranchManagerIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_branches_manager_user_id",
            schema: "organization",
            table: "branches",
            column: "ManagerUserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_branches_manager_user_id",
            schema: "organization",
            table: "branches");
    }
}
