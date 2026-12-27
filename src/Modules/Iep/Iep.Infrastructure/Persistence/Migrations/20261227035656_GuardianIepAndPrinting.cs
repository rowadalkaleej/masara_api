using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227035656_GuardianIepAndPrinting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsCancelledShown",
            schema: "iep",
            table: "ieps",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "iep_printings",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                PrintedBy = table.Column<Guid>(type: "uuid", nullable: false),
                PrintedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_printings", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_printings_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_ieps_cancelled_shown",
            schema: "iep",
            table: "ieps",
            sql: "NOT \"IsCancelledShown\" OR (\"Status\" = 'Cancelled' AND \"GuardianView\" IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_iep_printings_IepId",
            schema: "iep",
            table: "iep_printings",
            column: "IepId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_printings",
            schema: "iep");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ieps_cancelled_shown",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "IsCancelledShown",
            schema: "iep",
            table: "ieps");
    }
}
