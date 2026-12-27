using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227043125_NextIep : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ObjectivesChosenAt",
            schema: "iep",
            table: "ieps",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "PreparedFromId",
            schema: "iep",
            table: "ieps",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CarriedOverFromId",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_deletions",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                Reason = table.Column<string>(type: "text", nullable: false),
                DeletedBy = table.Column<Guid>(type: "uuid", nullable: false),
                DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PrintedBy = table.Column<Guid[]>(type: "uuid[]", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_deletions", x => x.IepId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ieps_PreparedFromId",
            schema: "iep",
            table: "ieps",
            column: "PreparedFromId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_CarriedOverFromId",
            schema: "iep",
            table: "iep_objectives",
            column: "CarriedOverFromId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_objectives_carried_over_once",
            schema: "iep",
            table: "iep_objectives",
            columns: new[] { "IepId", "CarriedOverFromId" },
            unique: true,
            filter: "\"CarriedOverFromId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_iep_deletions_StudentId",
            schema: "iep",
            table: "iep_deletions",
            column: "StudentId");

        migrationBuilder.AddForeignKey(
            name: "FK_iep_objectives_iep_objectives_CarriedOverFromId",
            schema: "iep",
            table: "iep_objectives",
            column: "CarriedOverFromId",
            principalSchema: "iep",
            principalTable: "iep_objectives",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_ieps_ieps_PreparedFromId",
            schema: "iep",
            table: "ieps",
            column: "PreparedFromId",
            principalSchema: "iep",
            principalTable: "ieps",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_iep_objectives_iep_objectives_CarriedOverFromId",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropForeignKey(
            name: "FK_ieps_ieps_PreparedFromId",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropTable(
            name: "iep_deletions",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_ieps_PreparedFromId",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropIndex(
            name: "IX_iep_objectives_CarriedOverFromId",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropIndex(
            name: "ux_iep_objectives_carried_over_once",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "ObjectivesChosenAt",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "PreparedFromId",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "CarriedOverFromId",
            schema: "iep",
            table: "iep_objectives");
    }
}
