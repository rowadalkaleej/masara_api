using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227033443_IepReviews : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "iep_reviews",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                ReviewedOn = table.Column<DateOnly>(type: "date", nullable: false),
                Recommendations = table.Column<string>(type: "text", nullable: false),
                RecordedBy = table.Column<Guid>(type: "uuid", nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CorrectedBy = table.Column<Guid>(type: "uuid", nullable: true),
                CorrectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_reviews", x => x.Id);
                table.CheckConstraint("ck_iep_reviews_corrected", "(\"CorrectedAt\" IS NULL) = (\"CorrectedBy\" IS NULL)");
                table.ForeignKey(
                    name: "FK_iep_reviews_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "review_reminders",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                TermId = table.Column<Guid>(type: "uuid", nullable: false),
                TermEnd = table.Column<DateOnly>(type: "date", nullable: false),
                RemindedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_review_reminders", x => new { x.IepId, x.TermId });
                table.ForeignKey(
                    name: "FK_review_reminders_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_review_decisions",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReviewId = table.Column<Guid>(type: "uuid", nullable: false),
                GoalId = table.Column<Guid>(type: "uuid", nullable: false),
                Decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_review_decisions", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_review_decisions_iep_goals_GoalId",
                    column: x => x.GoalId,
                    principalSchema: "iep",
                    principalTable: "iep_goals",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_iep_review_decisions_iep_reviews_ReviewId",
                    column: x => x.ReviewId,
                    principalSchema: "iep",
                    principalTable: "iep_reviews",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_review_files",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReviewId = table.Column<Guid>(type: "uuid", nullable: true),
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                AttachedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AttachedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReplacedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_review_files", x => x.Id);
                table.CheckConstraint("ck_iep_review_files_current", "\"ReviewId\" IS NOT NULL OR \"ReplacedAt\" IS NOT NULL");
                table.ForeignKey(
                    name: "FK_iep_review_files_iep_reviews_ReviewId",
                    column: x => x.ReviewId,
                    principalSchema: "iep",
                    principalTable: "iep_reviews",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_iep_review_files_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "iep_review_views",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReviewId = table.Column<Guid>(type: "uuid", nullable: false),
                AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                Text = table.Column<string>(type: "text", nullable: false),
                WrittenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_review_views", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_review_views_iep_reviews_ReviewId",
                    column: x => x.ReviewId,
                    principalSchema: "iep",
                    principalTable: "iep_reviews",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_review_file_openings",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ReviewFileId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_review_file_openings", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_review_file_openings_iep_review_files_ReviewFileId",
                    column: x => x.ReviewFileId,
                    principalSchema: "iep",
                    principalTable: "iep_review_files",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_decisions_GoalId",
            schema: "iep",
            table: "iep_review_decisions",
            column: "GoalId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_decisions_ReviewId_GoalId",
            schema: "iep",
            table: "iep_review_decisions",
            columns: new[] { "ReviewId", "GoalId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_file_openings_ReviewFileId",
            schema: "iep",
            table: "iep_review_file_openings",
            column: "ReviewFileId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_files_IepId",
            schema: "iep",
            table: "iep_review_files",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_files_ReviewId",
            schema: "iep",
            table: "iep_review_files",
            column: "ReviewId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_review_files_one_current",
            schema: "iep",
            table: "iep_review_files",
            column: "ReviewId",
            unique: true,
            filter: "\"ReplacedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_iep_review_views_ReviewId_AuthorId",
            schema: "iep",
            table: "iep_review_views",
            columns: new[] { "ReviewId", "AuthorId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_iep_reviews_IepId",
            schema: "iep",
            table: "iep_reviews",
            column: "IepId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_review_decisions",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_review_file_openings",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_review_views",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "review_reminders",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_review_files",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_reviews",
            schema: "iep");
    }
}
