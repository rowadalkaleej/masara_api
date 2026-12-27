using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227025458_EndIeps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_suggestions_decided",
            schema: "iep",
            table: "iep_suggestions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_rejected",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            schema: "iep",
            table: "ieps",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "EndedAt",
            schema: "iep",
            table: "ieps",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "EndedBy",
            schema: "iep",
            table: "ieps",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "EndedHow",
            schema: "iep",
            table: "ieps",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RejectCode",
            schema: "iep",
            table: "iep_suggestions",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RejectCode",
            schema: "iep",
            table: "iep_objectives",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "DoneBy",
            schema: "iep",
            table: "iep_history",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.CreateTable(
            name: "end_notices",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                ToldAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_end_notices", x => new { x.IepId, x.EndDate });
                table.ForeignKey(
                    name: "FK_end_notices_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ieps_EndDate",
            schema: "iep",
            table: "ieps",
            column: "EndDate",
            filter: "\"Status\" = 'Active'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ieps_ended",
            schema: "iep",
            table: "ieps",
            sql: "(\"Status\" IN ('Completed', 'Cancelled')) = (\"EndedAt\" IS NOT NULL) AND (\"EndedHow\" IS NULL) = (\"EndedAt\" IS NULL) AND (\"Status\" = 'Cancelled') = (\"EndedHow\" IS NOT DISTINCT FROM 'Cancelled') AND (\"Status\" = 'Cancelled') = (\"CancelReason\" IS NOT NULL) AND (\"EndedBy\" IS NULL) = (\"EndedHow\" IS NULL OR \"EndedHow\" = 'ByItself')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_suggestions_decided",
            schema: "iep",
            table: "iep_suggestions",
            sql: "(\"Status\" = 'Waiting') = (\"DecidedAt\" IS NULL) AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL OR \"RejectCode\" IS NOT NULL) AND (\"RejectCode\" IS NULL OR \"Status\" = 'Rejected')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_rejected",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"RejectReason\" is not null or \"RejectCode\" is not null) = (\"OwnText\" is not distinct from 'Rejected') and (\"RejectReason\" is null or \"RejectCode\" is null)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "end_notices",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_ieps_EndDate",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ieps_ended",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_suggestions_decided",
            schema: "iep",
            table: "iep_suggestions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_rejected",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "CancelReason",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "EndedAt",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "EndedBy",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "EndedHow",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "RejectCode",
            schema: "iep",
            table: "iep_suggestions");

        migrationBuilder.DropColumn(
            name: "RejectCode",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.AlterColumn<Guid>(
            name: "DoneBy",
            schema: "iep",
            table: "iep_history",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_suggestions_decided",
            schema: "iep",
            table: "iep_suggestions",
            sql: "(\"Status\" = 'Waiting') = (\"DecidedBy\" IS NULL) AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_rejected",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"RejectReason\" is not null) = (\"OwnText\" is not distinct from 'Rejected')");
    }
}
