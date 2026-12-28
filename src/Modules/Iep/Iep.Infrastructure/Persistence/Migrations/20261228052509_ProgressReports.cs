using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228052509_ProgressReports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "progress_reports",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                FirstDay = table.Column<DateOnly>(type: "date", nullable: false),
                LastDay = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                OverallComment = table.Column<string>(type: "text", nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Snapshot = table.Column<string>(type: "jsonb", nullable: true),
                PublishedBy = table.Column<Guid>(type: "uuid", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DiscardReason = table.Column<string>(type: "text", nullable: true),
                DiscardedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DiscardedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_progress_reports", x => x.Id);
                table.CheckConstraint("ck_progress_reports_discarded", "(\"Status\" = 'Discarded') = (\"DiscardReason\" IS NOT NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedBy\" IS NULL) AND (\"DiscardReason\" IS NULL) = (\"DiscardedAt\" IS NULL)");
                table.CheckConstraint("ck_progress_reports_period", "\"LastDay\" >= \"FirstDay\"");
                table.CheckConstraint("ck_progress_reports_published", "(\"Status\" = 'Published') = (\"Snapshot\" IS NOT NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedBy\" IS NULL) AND (\"Snapshot\" IS NULL) = (\"PublishedAt\" IS NULL) AND (\"Status\" <> 'Published' OR \"OverallComment\" IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_progress_reports_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "report_comments",
            schema: "iep",
            columns: table => new
            {
                ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                Text = table.Column<string>(type: "text", nullable: true),
                WrittenBy = table.Column<Guid>(type: "uuid", nullable: false),
                WrittenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_report_comments", x => new { x.ReportId, x.ObjectiveId });
                table.ForeignKey(
                    name: "FK_report_comments_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_report_comments_progress_reports_ReportId",
                    column: x => x.ReportId,
                    principalSchema: "iep",
                    principalTable: "progress_reports",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "report_notes",
            schema: "iep",
            columns: table => new
            {
                ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectiveId = table.Column<Guid>(type: "uuid", nullable: false),
                Text = table.Column<string>(type: "text", nullable: true),
                WrittenBy = table.Column<Guid>(type: "uuid", nullable: false),
                WrittenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_report_notes", x => new { x.ReportId, x.ObjectiveId });
                table.ForeignKey(
                    name: "FK_report_notes_iep_objectives_ObjectiveId",
                    column: x => x.ObjectiveId,
                    principalSchema: "iep",
                    principalTable: "iep_objectives",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_report_notes_progress_reports_ReportId",
                    column: x => x.ReportId,
                    principalSchema: "iep",
                    principalTable: "progress_reports",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "report_openings",
            schema: "iep",
            columns: table => new
            {
                ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                GuardianId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_report_openings", x => new { x.ReportId, x.GuardianId });
                table.ForeignKey(
                    name: "FK_report_openings_progress_reports_ReportId",
                    column: x => x.ReportId,
                    principalSchema: "iep",
                    principalTable: "progress_reports",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_progress_reports_CreatedAt",
            schema: "iep",
            table: "progress_reports",
            column: "CreatedAt",
            filter: "\"Status\" = 'Draft'");

        migrationBuilder.CreateIndex(
            name: "IX_progress_reports_IepId",
            schema: "iep",
            table: "progress_reports",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_report_comments_ObjectiveId",
            schema: "iep",
            table: "report_comments",
            column: "ObjectiveId");

        migrationBuilder.CreateIndex(
            name: "IX_report_notes_ObjectiveId",
            schema: "iep",
            table: "report_notes",
            column: "ObjectiveId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "report_comments",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "report_notes",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "report_openings",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "progress_reports",
            schema: "iep");
    }
}
