using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226221106_SetUpAndEditIeps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ChangedAt",
            schema: "iep",
            table: "ieps",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "HasDefaultRule",
            schema: "iep",
            table: "iep_objectives",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "activation_reminders",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_activation_reminders", x => x.IepId);
                table.ForeignKey(
                    name: "FK_activation_reminders_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ieps_ActivateBy",
            schema: "iep",
            table: "ieps",
            column: "ActivateBy",
            filter: "\"Status\" = 'Draft'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "activation_reminders",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_ieps_ActivateBy",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "ChangedAt",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "HasDefaultRule",
            schema: "iep",
            table: "iep_objectives");
    }
}
