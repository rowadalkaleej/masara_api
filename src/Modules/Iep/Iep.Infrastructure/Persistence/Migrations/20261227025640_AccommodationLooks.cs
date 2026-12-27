using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227025640_AccommodationLooks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ChangedAt",
            schema: "iep",
            table: "iep_accommodations",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "accommodation_looks",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                SeenUpTo = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accommodation_looks", x => new { x.IepId, x.TeacherId });
                table.ForeignKey(
                    name: "FK_accommodation_looks_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "accommodation_looks",
            schema: "iep");

        migrationBuilder.DropColumn(
            name: "ChangedAt",
            schema: "iep",
            table: "iep_accommodations");
    }
}
