using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227194240_ObjectiveMastery : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "CheckOfMastery",
            schema: "iep",
            table: "iep_session_results",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "CheckOn",
            schema: "iep",
            table: "iep_objectives",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsCheckNotReached",
            schema: "iep",
            table: "iep_objectives",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "MasteredAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "MasteredBy",
            schema: "iep",
            table: "iep_objectives",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MasteryNumber",
            schema: "iep",
            table: "iep_objectives",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "MasteryReason",
            schema: "iep",
            table: "iep_objectives",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReopenedAt",
            schema: "iep",
            table: "iep_objectives",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ReopenedOn",
            schema: "iep",
            table: "iep_objectives",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RuleSinceMastery",
            schema: "iep",
            table: "iep_objectives",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_iep_session_results_one_check",
            schema: "iep",
            table: "iep_session_results",
            columns: new[] { "ObjectiveId", "CheckOfMastery" },
            unique: true,
            filter: "\"CheckOfMastery\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_mastered",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"Status\" = 'Mastered') = (\"MasteredAt\" is not null) and (\"MasteredAt\" is null) = (\"MasteredBy\" is null) and (\"MasteredAt\" is null) = (\"RuleSinceMastery\" is null) and (\"MasteredAt\" is not null or (\"MasteryReason\" is null and \"CheckOn\" is null and not \"IsCheckNotReached\"))");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_objectives_reopened",
            schema: "iep",
            table: "iep_objectives",
            sql: "(\"ReopenedAt\" is null) = (\"ReopenedOn\" is null)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_iep_session_results_one_check",
            schema: "iep",
            table: "iep_session_results");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_mastered",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_objectives_reopened",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "CheckOfMastery",
            schema: "iep",
            table: "iep_session_results");

        migrationBuilder.DropColumn(
            name: "CheckOn",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "IsCheckNotReached",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "MasteredAt",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "MasteredBy",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "MasteryNumber",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "MasteryReason",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "ReopenedAt",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "ReopenedOn",
            schema: "iep",
            table: "iep_objectives");

        migrationBuilder.DropColumn(
            name: "RuleSinceMastery",
            schema: "iep",
            table: "iep_objectives");
    }
}
