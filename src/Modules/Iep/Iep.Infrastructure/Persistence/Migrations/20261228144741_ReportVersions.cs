using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228144741_ReportVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_discarded",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_published",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.AlterColumn<Guid>(
            name: "CreatedBy",
            schema: "iep",
            table: "progress_reports",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "DiscardCode",
            schema: "iep",
            table: "progress_reports",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "FollowsId",
            schema: "iep",
            table: "progress_reports",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "IepReopenedAt",
            schema: "iep",
            table: "progress_reports",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "IepReopeningReason",
            schema: "iep",
            table: "progress_reports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Kind",
            schema: "iep",
            table: "progress_reports",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "OnDemand");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReplacedAt",
            schema: "iep",
            table: "progress_reports",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RootId",
            schema: "iep",
            table: "progress_reports",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "TermId",
            schema: "iep",
            table: "progress_reports",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TermNameAr",
            schema: "iep",
            table: "progress_reports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TermNameEn",
            schema: "iep",
            table: "progress_reports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TermYearAr",
            schema: "iep",
            table: "progress_reports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TermYearEn",
            schema: "iep",
            table: "progress_reports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "VersionNumber",
            schema: "iep",
            table: "progress_reports",
            type: "integer",
            nullable: false,
            defaultValue: 1);

        migrationBuilder.AddColumn<string>(
            name: "WithdrawReason",
            schema: "iep",
            table: "progress_reports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "WithdrawnAt",
            schema: "iep",
            table: "progress_reports",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "WithdrawnBy",
            schema: "iep",
            table: "progress_reports",
            type: "uuid",
            nullable: true);

        // Every report from before the versions is the first of its own.
        migrationBuilder.Sql("update iep.progress_reports set \"RootId\" = \"Id\";");

        migrationBuilder.CreateIndex(
            name: "IX_progress_reports_FollowsId",
            schema: "iep",
            table: "progress_reports",
            column: "FollowsId");

        migrationBuilder.CreateIndex(
            name: "IX_progress_reports_RootId",
            schema: "iep",
            table: "progress_reports",
            column: "RootId");

        migrationBuilder.CreateIndex(
            name: "ux_progress_reports_one_draft_after",
            schema: "iep",
            table: "progress_reports",
            column: "FollowsId",
            unique: true,
            filter: "\"Status\" = 'Draft'");

        migrationBuilder.CreateIndex(
            name: "ux_progress_reports_one_of_a_term",
            schema: "iep",
            table: "progress_reports",
            columns: new[] { "IepId", "TermId" },
            unique: true,
            filter: "\"TermId\" IS NOT NULL AND \"FollowsId\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_progress_reports_one_published",
            schema: "iep",
            table: "progress_reports",
            column: "RootId",
            unique: true,
            filter: "\"Status\" = 'Published'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_discarded",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"Status\" = 'Discarded') = (\"DiscardedAt\" IS NOT NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedBy\" IS NULL) AND num_nonnulls(\"DiscardReason\", \"DiscardCode\") = num_nonnulls(\"DiscardedAt\")");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_iep_reopened",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"IepReopenedAt\" IS NULL) = (\"IepReopeningReason\" IS NULL) AND (\"IepReopenedAt\" IS NULL OR \"Kind\" = 'Final' AND \"Snapshot\" IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_published",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"Status\" IN ('Published', 'Replaced', 'Withdrawn')) = (\"Snapshot\" IS NOT NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedBy\" IS NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedAt\" IS NULL) AND (\"Snapshot\" IS NULL OR \"OverallComment\" IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_replaced",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"Status\" = 'Replaced') = (\"ReplacedAt\" IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_term",
            schema: "iep",
            table: "progress_reports",
            sql: "num_nonnulls(\"TermId\", \"TermNameAr\", \"TermNameEn\", \"TermYearAr\", \"TermYearEn\") = CASE WHEN \"Kind\" = 'Term' THEN 5 ELSE 0 END");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_version",
            schema: "iep",
            table: "progress_reports",
            sql: "\"VersionNumber\" >= 1 AND (\"FollowsId\" IS NULL) = (\"VersionNumber\" = 1) AND (\"FollowsId\" IS NULL) = (\"RootId\" = \"Id\")");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_withdrawn",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"Status\" = 'Withdrawn') = (\"WithdrawnAt\" IS NOT NULL) AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawnBy\" IS NULL) AND (\"WithdrawnAt\" IS NULL) = (\"WithdrawReason\" IS NULL)");

        migrationBuilder.AddForeignKey(
            name: "FK_progress_reports_progress_reports_FollowsId",
            schema: "iep",
            table: "progress_reports",
            column: "FollowsId",
            principalSchema: "iep",
            principalTable: "progress_reports",
            principalColumn: "Id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_progress_reports_progress_reports_FollowsId",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropIndex(
            name: "IX_progress_reports_FollowsId",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropIndex(
            name: "IX_progress_reports_RootId",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropIndex(
            name: "ux_progress_reports_one_draft_after",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropIndex(
            name: "ux_progress_reports_one_of_a_term",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropIndex(
            name: "ux_progress_reports_one_published",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_discarded",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_iep_reopened",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_published",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_replaced",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_term",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_version",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropCheckConstraint(
            name: "ck_progress_reports_withdrawn",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "DiscardCode",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "FollowsId",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "IepReopenedAt",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "IepReopeningReason",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "Kind",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "ReplacedAt",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "RootId",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "TermId",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "TermNameAr",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "TermNameEn",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "TermYearAr",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "TermYearEn",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "VersionNumber",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "WithdrawReason",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "WithdrawnAt",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.DropColumn(
            name: "WithdrawnBy",
            schema: "iep",
            table: "progress_reports");

        migrationBuilder.AlterColumn<Guid>(
            name: "CreatedBy",
            schema: "iep",
            table: "progress_reports",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_discarded",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"Status\" = 'Discarded') = (\"DiscardReason\" IS NOT NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedBy\" IS NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedAt\" IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_progress_reports_published",
            schema: "iep",
            table: "progress_reports",
            sql: "(\"Status\" = 'Published') = (\"Snapshot\" IS NOT NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedBy\" IS NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedAt\" IS NULL) AND (\"Status\" <> 'Published' OR \"OverallComment\" IS NOT NULL)");
    }
}
