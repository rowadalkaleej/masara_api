using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Iep.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261229001116_SessionFormsAndFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateOnly>(
            name: "FormerGroupDay",
            schema: "iep",
            table: "iep_sessions",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "FormerGroupId",
            schema: "iep",
            table: "iep_sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "HadErasedPartner",
            schema: "iep",
            table: "iep_sessions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "ReturnsToGroup",
            schema: "iep",
            table: "iep_sessions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "WasHeldInGroup",
            schema: "iep",
            table: "iep_sessions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "DraftSessionId",
            schema: "iep",
            table: "iep_history",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "iep_session_answers",
            schema: "iep",
            columns: table => new
            {
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                QuestionId = table.Column<Guid>(type: "uuid", nullable: false),
                QuestionAr = table.Column<string>(type: "text", nullable: false),
                QuestionEn = table.Column<string>(type: "text", nullable: false),
                Timing = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                Text = table.Column<string>(type: "text", nullable: false),
                AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_answers", x => new { x.SessionId, x.QuestionId });
                table.ForeignKey(
                    name: "FK_iep_session_answers_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "iep_session_file_openings",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                SessionFileId = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedBy = table.Column<Guid>(type: "uuid", nullable: false),
                OpenedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_file_openings", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "iep_session_file_removals",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                FileId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                MadeBy = table.Column<Guid>(type: "uuid", nullable: false),
                MadeAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "text", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RejectReason = table.Column<string>(type: "text", nullable: true),
                RejectCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_file_removals", x => x.Id);
                table.CheckConstraint("ck_iep_session_file_removals_decided", "(\"Status\" IN ('Accepted', 'Rejected')) = (\"DecidedAt\" IS NOT NULL) AND (\"DecidedBy\" IS NULL) = (\"DecidedAt\" IS NULL OR \"RejectCode\" IS NOT NULL) AND (\"Status\" = 'Rejected') = (\"RejectReason\" IS NOT NULL OR \"RejectCode\" IS NOT NULL) AND (\"RejectReason\" IS NULL OR \"RejectCode\" IS NULL)");
                table.ForeignKey(
                    name: "FK_iep_session_file_removals_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "iep_session_files",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                IsAddedAfterSigning = table.Column<bool>(type: "boolean", nullable: false),
                IsShownToGuardians = table.Column<bool>(type: "boolean", nullable: false),
                AreGuardiansTold = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_files", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_session_files_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "iep_session_required_files",
            schema: "iep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                RequiredBy = table.Column<Guid>(type: "uuid", nullable: false),
                RequiredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_iep_session_required_files", x => x.Id);
                table.ForeignKey(
                    name: "FK_iep_session_required_files_iep_sessions_SessionId",
                    column: x => x.SessionId,
                    principalSchema: "iep",
                    principalTable: "iep_sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_iep_sessions_FormerGroupId",
            schema: "iep",
            table: "iep_sessions",
            column: "FormerGroupId",
            filter: "\"FormerGroupId\" IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_former_group",
            schema: "iep",
            table: "iep_sessions",
            sql: "(\"FormerGroupId\" IS NULL) = (\"FormerGroupDay\" IS NULL) AND (NOT \"ReturnsToGroup\" OR (\"FormerGroupId\" IS NOT NULL AND \"GroupId\" IS NULL))");

        migrationBuilder.AddCheckConstraint(
            name: "ck_iep_sessions_held_in_group",
            schema: "iep",
            table: "iep_sessions",
            sql: "NOT \"WasHeldInGroup\" OR \"Status\" NOT IN ('Planned', 'NotHeld')");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_file_openings_SessionFileId",
            schema: "iep",
            table: "iep_session_file_openings",
            column: "SessionFileId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_file_openings_StudentId",
            schema: "iep",
            table: "iep_session_file_openings",
            column: "StudentId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_file_removals_FileId",
            schema: "iep",
            table: "iep_session_file_removals",
            column: "FileId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_file_removals_SessionId",
            schema: "iep",
            table: "iep_session_file_removals",
            column: "SessionId");

        migrationBuilder.CreateIndex(
            name: "ux_iep_session_file_removals_one_waiting",
            schema: "iep",
            table: "iep_session_file_removals",
            column: "FileId",
            unique: true,
            filter: "\"Status\" = 'Waiting'");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_files_SessionId",
            schema: "iep",
            table: "iep_session_files",
            column: "SessionId");

        migrationBuilder.CreateIndex(
            name: "IX_iep_session_required_files_SessionId",
            schema: "iep",
            table: "iep_session_required_files",
            column: "SessionId");

        // One that was started stays in its group, so the group says which were held in one.
        migrationBuilder.Sql(
            """
            UPDATE iep.iep_sessions SET "WasHeldInGroup" = TRUE WHERE "GroupId" IS NOT NULL AND "Status" IN ('Draft', 'Incomplete', 'Complete');
            """);

        // The part is gone: files are shown one by one. The templates that have it are changed by the catalog.
        migrationBuilder.Sql(
            """
            UPDATE iep.ieps SET "GuardianSees" = array_remove("GuardianSees", 'PhotosVideosAndFiles'), "GuardianView" = array_remove("GuardianView", 'PhotosVideosAndFiles')
            WHERE 'PhotosVideosAndFiles' = ANY ("GuardianSees") OR 'PhotosVideosAndFiles' = ANY ("GuardianView");

            UPDATE iep.iep_history
            SET "Changes" = regexp_replace("Changes"::text, ',PhotosVideosAndFiles|PhotosVideosAndFiles,|PhotosVideosAndFiles', '', 'g')::jsonb
            WHERE "Changes"::text LIKE '%PhotosVideosAndFiles%';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "iep_session_answers",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_session_file_openings",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_session_file_removals",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_session_files",
            schema: "iep");

        migrationBuilder.DropTable(
            name: "iep_session_required_files",
            schema: "iep");

        migrationBuilder.DropIndex(
            name: "IX_iep_sessions_FormerGroupId",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_former_group",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_iep_sessions_held_in_group",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "FormerGroupDay",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "FormerGroupId",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "HadErasedPartner",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "ReturnsToGroup",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "WasHeldInGroup",
            schema: "iep",
            table: "iep_sessions");

        migrationBuilder.DropColumn(
            name: "DraftSessionId",
            schema: "iep",
            table: "iep_history");
    }
}
