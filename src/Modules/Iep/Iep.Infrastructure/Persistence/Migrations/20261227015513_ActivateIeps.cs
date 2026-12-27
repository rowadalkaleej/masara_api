using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261227015513_ActivateIeps : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "EndDate",
            schema: "iep",
            table: "ieps",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string[]>(
            name: "GuardianView",
            schema: "iep",
            table: "ieps",
            type: "text[]",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "GuardianViewAt",
            schema: "iep",
            table: "ieps",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "GuardianViewBy",
            schema: "iep",
            table: "ieps",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "StartDate",
            schema: "iep",
            table: "ieps",
            type: "date",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_meeting_copies",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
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
                table.PrimaryKey("PK_iep_meeting_copies", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_meeting_copies_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "iep_team_meetings",
            schema: "iep",
            columns: table => new
            {
                IepId = table.Column<Guid>(type: "uuid", nullable: false),
                HeldOn = table.Column<DateOnly>(type: "date", nullable: false),
                Attendees = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                RecordedBy = table.Column<Guid>(type: "uuid", nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_team_meetings", x => x.IepId);
                table.ForeignKey(
                    name: "FK_iep_team_meetings_ieps_IepId",
                    column: x => x.IepId,
                    principalSchema: "iep",
                    principalTable: "ieps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "iep_meeting_copy_openings",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MeetingCopyId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_meeting_copy_openings", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_meeting_copy_openings_iep_meeting_copies_MeetingCopyId",
                    column: x => x.MeetingCopyId,
                    principalSchema: "iep",
                    principalTable: "iep_meeting_copies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_ieps_active_dates",
            schema: "iep",
            table: "ieps",
            sql: "\"Status\" <> 'Active' OR \"StartDate\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ieps_dates",
            schema: "iep",
            table: "ieps",
            sql: "(\"StartDate\" IS NULL) = (\"EndDate\" IS NULL) AND \"EndDate\" >= \"StartDate\"");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ieps_draft",
            schema: "iep",
            table: "ieps",
            sql: "\"Status\" <> 'Draft' OR (\"StartDate\" IS NULL AND \"GuardianView\" IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_iep_meeting_copies_IepId",
            schema: "iep",
            table: "iep_meeting_copies",
            column: "IepId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_meeting_copies_one_current",
            schema: "iep",
            table: "iep_meeting_copies",
            column: "IepId",
            unique: true,
            filter: "\"ReplacedAt\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_iep_meeting_copy_openings_MeetingCopyId",
            schema: "iep",
            table: "iep_meeting_copy_openings",
            column: "MeetingCopyId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_meeting_copy_openings",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_team_meetings",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_meeting_copies",
            schema: "iep");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ieps_active_dates",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ieps_dates",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ieps_draft",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "EndDate",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "GuardianView",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "GuardianViewAt",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "GuardianViewBy",
            schema: "iep",
            table: "ieps");

        migrationBuilder.DropColumn(
            name: "StartDate",
            schema: "iep",
            table: "ieps");
    }
}
