using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Students.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
internal partial class _20261228064005_AttendedStudents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BackupExpiresOn",
            schema: "students",
            table: "erasure_messages");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "LastLeftAt",
            schema: "students",
            table: "students",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "HasAttended",
            schema: "students",
            table: "students",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "file_changes",
            schema: "students",
            columns: table => new
            {
                StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_file_changes", x => x.StudentId);
                table.ForeignKey(
                    name: "FK_file_changes_students_StudentId",
                    column: x => x.StudentId,
                    principalSchema: "students",
                    principalTable: "students",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.Sql("""
            INSERT INTO students.file_changes ("StudentId", "ChangedAt") SELECT "Id", "FileChangedAt" FROM students.students WHERE "FileChangedAt" IS NOT NULL;
            """);

        migrationBuilder.DropColumn(
            name: "FileChangedAt",
            schema: "students",
            table: "students");

        // What is known of an earlier status: the one now, an enrolment, and the audit log, which writes the status as its number (1 is an applicant). An applicant whose
        // rest was erased has lost all of it, so without the day of the last change it is not sure, and counts as one who was here.
        migrationBuilder.Sql("""
            UPDATE students.students s SET
                "LastLeftAt" = coalesce(s."LeftAt", (
                    SELECT max((a.new_values ->> 'LeftAt')::timestamptz) FROM shared.audit_logs a WHERE a.entity_name = 'Student' AND a.entity_id = s."Id"::text)),
                "HasAttended" = s."Status" <> 1 OR s."LeftAt" IS NOT NULL
                    OR EXISTS (SELECT 1 FROM students.enrolments e WHERE e."StudentId" = s."Id")
                    OR EXISTS (SELECT 1 FROM shared.audit_logs a WHERE a.entity_name = 'Student' AND a.entity_id = s."Id"::text
                        AND (coalesce(a.old_values ->> 'Status', '1') <> '1' OR coalesce(a.new_values ->> 'Status', '1') <> '1'))
                    OR EXISTS (SELECT 1 FROM students.erasures x WHERE x."StudentId" = s."Id" AND x."Rest")
                        AND NOT EXISTS (SELECT 1 FROM students.file_changes c WHERE c."StudentId" = s."Id");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "FileChangedAt",
            schema: "students",
            table: "students",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE students.students s SET "FileChangedAt" = c."ChangedAt" FROM students.file_changes c WHERE c."StudentId" = s."Id";
            """);

        migrationBuilder.DropTable(
            name: "file_changes",
            schema: "students");

        migrationBuilder.DropColumn(
            name: "HasAttended",
            schema: "students",
            table: "students");

        migrationBuilder.DropColumn(
            name: "LastLeftAt",
            schema: "students",
            table: "students");

        migrationBuilder.AddColumn<DateOnly>(
            name: "BackupExpiresOn",
            schema: "students",
            table: "erasure_messages",
            type: "date",
            nullable: true);
    }
}
