using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261226230845_PendingObjectives : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "AuthorId",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "DecidedAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "DecidedBy",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnText",
            schema: "iep",
            table: "iep_objectives",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RejectReason",
            schema: "iep",
            table: "iep_objectives",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "SentAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_objectives_AuthorId",
            schema: "iep",
            table: "iep_objectives",
            column: "AuthorId",
            filter: "\"OwnText\" = 'Rejected'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_author",
            schema: "iep",
            table: "iep_objectives",
            sql: "\"OwnText\" is null or (\"AuthorId\" is not null and \"SentAt\" is not null)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_pending",
            schema: "iep",
            table: "iep_objectives",
            sql: "coalesce(\"OwnText\", 'Approved') = 'Approved' or \"Status\" = 'NotStarted'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_rejected",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"RejectReason\" is not null) = (\"OwnText\" is not distinct from 'Rejected')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_source",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"CatalogObjectiveId\" is null) = (\"OwnText\" is not null)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_iep_objectives_AuthorId",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_author",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_pending",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_rejected",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_source",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "AuthorId",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "DecidedAt",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "DecidedBy",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "OwnText",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "RejectReason",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "SentAt",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.AlterColumn<Guid>(
            name: "CatalogObjectiveId",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
